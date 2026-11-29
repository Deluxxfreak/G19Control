using G19Control.Localization;
using G19Control.Core.Devices;

namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Writes one profile generation to the 64 KiB onboard image. The transport is injected, so the
/// whole state machine can be exercised headlessly; no device is touched by this class itself.
/// </summary>
public sealed class ProfileContainerSyncService
{
    private readonly IOnboardMemoryAccess _memory;

    public ProfileContainerSyncService(IOnboardMemoryAccess memory)
    {
        _memory = memory ?? throw new ArgumentNullException(nameof(memory));
    }

    public ContainerSyncResult Sync(ContainerSyncRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new Run(_memory, request).Execute();
    }

    private sealed class Run
    {
        private const int PageSize = ContainerConstants.PageSize;
        private const int SlotPages = ContainerConstants.SlotPages;
        private const int TotalPages = ContainerConstants.TotalPages;

        private readonly IOnboardMemoryAccess _memory;
        private readonly ContainerSyncRequest _request;
        private readonly List<string> _steps = [];
        private readonly List<string> _warnings = [];
        private readonly List<ContainerDiagnosticEvent> _diagnostics = [];

        private byte[]? _backup;
        private string? _recoveryPath;
        private bool _writesStarted;
        private ContainerMode? _mode;
        private byte[]? _written;
        private uint? _generation;

        public Run(IOnboardMemoryAccess memory, ContainerSyncRequest request)
        {
            _memory = memory;
            _request = request;
        }

        public ContainerSyncResult Execute()
        {
            // 1. Read and validate the current session before anything is changed.
            if (!_memory.TryReadImage(out var current, out var readError))
                return Fail(Translator.T("Onboard-Speicher konnte nicht gelesen werden: ") + readError);

            if (current.Length != ContainerConstants.TotalSize)
                return Fail($"Read-back lieferte {current.Length} Bytes statt {ContainerConstants.TotalSize}");

            var backup = current.ToArray();
            _backup = backup;
            _steps.Add(Translator.T("Vollständiger Read-back des aktuellen Speichers (64 KiB)."));

            if (!ProfileContainerLoader.TryLoad(current, out var loadResult, out var loadError)
                || loadResult?.Selected is null)
            {
                // Without a valid session there is no trustworthy copy to fall back to.
                return Fail(Translator.T("Kein gültiger Container auf dem Gerät; Sync abgebrochen: ") + loadError);
            }

            var selected = loadResult.Selected;
            var currentMode = (ContainerMode)selected.Header.Mode;
            var currentGeneration = selected.Header.Generation;
            AddRelocationWarnings(loadResult.Diagnostics);

            if (_request.ContainerUuid.Length != 16 || _request.DeviceId.Length != 16)
                return Fail(Translator.T("ContainerUUID und DeviceID müssen jeweils 16 Bytes haben."));

            if (!_request.ContainerUuid.AsSpan().SequenceEqual(selected.Header.ContainerUuid))
                _warnings.Add("ContainerUUID weicht vom bisherigen Container ab.");
            if (!_request.DeviceId.AsSpan().SequenceEqual(selected.Header.DeviceId))
                _warnings.Add("DeviceID weicht vom bisherigen Container ab.");

            if (currentGeneration == uint.MaxValue)
                return Fail("Die aktuelle Generation hat uint.MaxValue erreicht.");

            var generation = Math.Max(_request.Generation, currentGeneration + 1);
            if (generation != _request.Generation)
                _warnings.Add(Translator.TFormat($"Generation {_request.Generation} auf {generation} erhöht, damit die neue Generation eindeutig ist."));

            // 2. The complete padded size, not the raw profile size, decides the mode.
            var measurePlan = Plan(ContainerMode.Single, 0, 0, SlotRole.None, generation);
            if (!ProfileContainerBuilder.TryMeasureSlot(measurePlan, out var usedSize, out var measureError))
                return Fail(Translator.T("Container konnte nicht vorbereitet werden: ") + measureError);

            var targetMode = usedSize <= ContainerConstants.SlotSize
                ? ContainerMode.AB
                : ContainerMode.Single;
            _steps.Add(Translator.TFormat($"Vollständige Containergröße {usedSize} Bytes → Modus {targetMode}."));

            if (targetMode == ContainerMode.Single)
            {
                if (currentMode == ContainerMode.AB && !_request.AllowRedundancyLoss)
                    return Fail(Translator.T("Wechsel von A/B nach Single entfernt die Redundanz; ausdrückliche Zustimmung fehlt."));

                _warnings.Add(Translator.T("Single-Modus: keine Redundanz auf dem Gerät; die Host-Sicherung ist die einzige Rückfallebene."));
            }
            else if (currentMode == ContainerMode.Single)
            {
                _warnings.Add(Translator.T("Automatische Rückkehr zu A/B: die Redundanz wird wiederhergestellt."));
            }

            // 3. Build the complete target before the first write.
            byte[] target;
            int? targetHalf = null;
            try
            {
                if (targetMode == ContainerMode.Single)
                {
                    target = ProfileContainerBuilder.BuildSingle(Plan(targetMode, 0, 0, SlotRole.None, generation));
                }
                else if (currentMode == ContainerMode.Single)
                {
                    // Both slots are built completely in-memory before page 0 is invalidated.
                    target = ProfileContainerBuilder.BuildAB(
                        Plan(targetMode, 0, 0, SlotRole.Backup, generation),
                        Plan(targetMode, 1, 1, SlotRole.Active, generation));
                }
                else
                {
                    targetHalf = 1 - selected.PhysicalStartPage / SlotPages;
                    var slot = ProfileContainerBuilder.BuildSlotImage(
                        Plan(targetMode, (byte)targetHalf.Value, (byte)targetHalf.Value, SlotRole.Active, generation));
                    target = backup.ToArray();
                    Array.Copy(slot, targetHalf.Value * ContainerConstants.SlotSize, target,
                        targetHalf.Value * ContainerConstants.SlotSize, ContainerConstants.SlotSize);
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return Fail(Translator.T("Zielcontainer konnte nicht gebaut werden: ") + ex.Message);
            }

            _steps.Add(Translator.T("Zielcontainer vollständig im Host-Speicher gebaut und geprüft."));

            // 4. Byte-exact host copy before the first erase or write.
            var requestedPath = _request.RecoveryPath
                ?? ProfileContainerRecovery.CreateTimestampedPath(_request.TimestampUtc);
            if (!ProfileContainerRecovery.TrySave(backup, requestedPath, out _recoveryPath, out var saveError))
                return Fail(saveError);

            _steps.Add(Translator.T("Bytegenaue Host-Sicherung: ") + _recoveryPath);
            _writesStarted = true;

            var expected = target.ToArray();
            var writeError = "";

            switch (targetMode, currentMode)
            {
                case (ContainerMode.Single, _):
                    if (!Erase(0, out writeError) || !Erase(1, out writeError))
                        return Fail(writeError);
                    if (!WriteSlot(expected, 0, TotalPages, out writeError) || !Commit(out writeError))
                        return Fail(writeError);
                    if (!VerifyWhole(expected, out writeError))
                        return Fail(writeError);
                    break;

                case (ContainerMode.AB, ContainerMode.Single):
                    // (1) Slot B first: page 0 still points at the old Single container here.
                    if (!Erase(1, out writeError)
                        || !WriteSlot(expected, SlotPages, SlotPages, out writeError)
                        || !Commit(out writeError))
                        return Fail(writeError);
                    if (!VerifyHalf(expected, 1, out var afterB, out writeError)
                        || !ValidateSlot(afterB, 1, out writeError))
                        return Fail(writeError);
                    _steps.Add(Translator.T("Slot B vollständig geschrieben, committet, zurückgelesen und validiert."));

                    // (2) Explicitly invalidate page 0 so the loader can reach slot B.
                    var invalid = new byte[PageSize];
                    Array.Fill(invalid, (byte)0xFF);
                    if (!_memory.TryWritePage(0, invalid, out writeError)
                        || !Commit(out writeError)
                        || !VerifyPage(0, invalid, out writeError))
                        return Fail(writeError);
                    _steps.Add("Seite 0 explizit invalidiert (0xFF).");

                    // (3) Slot A with the same generation; both slots are valid only now.
                    if (!Erase(0, out writeError)
                        || !WriteSlot(expected, 0, SlotPages, out writeError)
                        || !Commit(out writeError)
                        || !VerifyHalf(expected, 0, out writeError))
                        return Fail(writeError);
                    _steps.Add(Translator.T("Slot A vollständig geschrieben, committet und zurückgelesen."));
                    break;

                case (ContainerMode.AB, ContainerMode.AB):
                    var half = targetHalf!.Value;
                    if (!Erase(half, out writeError)
                        || !WriteSlot(expected, half * SlotPages, SlotPages, out writeError)
                        || !Commit(out writeError)
                        || !VerifyHalf(expected, half, out var afterNew, out writeError)
                        || !ValidateSlot(afterNew, half, out writeError))
                        return Fail(writeError);
                    _steps.Add(Translator.TFormat($"Neue Generation in der freien Hälfte {half} geschrieben und validiert."));

                    // Both slots may briefly carry SLOT_ACTIVE; the higher generation still wins.
                    if (!CorrectOldRole(1 - half, expected, out var roleError))
                        _warnings.Add(Translator.T("Rollenkorrektur am alten Slot fehlgeschlagen (") + roleError
                            + Translator.T("). Sie wird beim nächsten Sync nachgeholt; die Auswahl bleibt über die Generation eindeutig."));
                    break;
            }

            // 5. Final independent read-back and selection check.
            if (!_memory.TryReadImage(out var final, out var finalReadError))
                return Fail(Translator.T("Finaler Read-back fehlgeschlagen: ") + finalReadError);

            if (!ProfileContainerLoader.TryLoad(final, out var finalLoad, out var finalLoadError)
                || finalLoad?.Selected is null)
                return Fail(Translator.T("Finale Validierung fehlgeschlagen: ") + finalLoadError);

            var finalHeader = finalLoad.Selected.Header;
            if (finalHeader.Generation != generation || finalHeader.Mode != (byte)targetMode)
                return Fail(Translator.TFormat($"Finaler Container hat Generation {finalHeader.Generation} und Modus {finalHeader.Mode}, erwartet {generation}/{targetMode}."));

            AddRelocationWarnings(finalLoad.Diagnostics);
            _steps.Add(Translator.T("Finaler Read-back und Loader-Auswahl: OK."));

            _mode = targetMode;
            _generation = generation;
            _written = expected;
            return new ContainerSyncResult
            {
                Success = true,
                Mode = targetMode,
                Generation = generation,
                WrittenImage = expected,
                RecoveryPath = _recoveryPath,
                Steps = _steps.ToArray(),
                Warnings = _warnings.ToArray(),
                Diagnostics = WithSyncOutcome(ContainerDiagnosticKind.SyncSucceeded, Translator.T("Sync erfolgreich abgeschlossen.")),
            };
        }

        private ContainerSyncResult Fail(string message, string? rollbackError = null)
        {
            var failure = message;
            var restored = false;

            if (_writesStarted && _backup is not null)
            {
                if (TryRestore(_backup, out var restoreError))
                {
                    restored = true;
                    _steps.Add(Translator.T("Rollback auf die bytegenaue Sicherung und Read-back: OK"));
                    _warnings.Add(Translator.T("Sync fehlgeschlagen; der Onboard-Zustand wurde aus der Sicherung wiederhergestellt."));
                }
                else
                {
                    rollbackError = Translator.T("Rollback fehlgeschlagen: ") + restoreError
                        + Translator.T("; der Gerätezustand ist nicht mehr garantiert gültig.");
                    _warnings.Add(rollbackError);
                }
            }

            if (rollbackError is not null)
                failure += " | " + rollbackError;

            return new ContainerSyncResult
            {
                Success = false,
                Error = failure,
                Mode = _mode,
                Generation = _generation,
                WrittenImage = _written,
                Restored = restored,
                RollbackError = rollbackError,
                RecoveryPath = _recoveryPath,
                Steps = _steps.ToArray(),
                Warnings = _warnings.ToArray(),
                Diagnostics = WithSyncOutcome(
                    rollbackError is not null ? ContainerDiagnosticKind.RollbackFailed : ContainerDiagnosticKind.SyncFailed,
                    failure),
            };
        }

        private IReadOnlyList<ContainerDiagnosticEvent> WithSyncOutcome(
            ContainerDiagnosticKind kind, string message)
        {
            if (!_diagnostics.Any(item => item.Kind is ContainerDiagnosticKind.SyncSucceeded
                    or ContainerDiagnosticKind.SyncFailed or ContainerDiagnosticKind.RollbackFailed))
            {
                _diagnostics.Add(new ContainerDiagnosticEvent(
                    kind,
                    _request.TimestampUtc,
                    UuidUtil.ToCanonical(_request.ContainerUuid),
                    _generation ?? _request.Generation,
                    0,
                    0,
                    message));
            }

            return _diagnostics.ToArray();
        }

        private SlotBuildPlan Plan(
            ContainerMode mode, byte physical, byte logical, SlotRole role, uint generation)
        {
            var timestamp = (ulong)Math.Max(0, _request.TimestampUtc.ToUnixTimeSeconds());
            return new SlotBuildPlan
            {
                Mode = mode,
                PhysicalSlotIndex = physical,
                LogicalSlotIndex = logical,
                Generation = generation,
                Role = role,
                ContainerUuid = _request.ContainerUuid,
                DeviceId = _request.DeviceId,
                CreatedTimestamp = timestamp,
                ModifiedTimestamp = timestamp,
                Profiles = _request.Profiles,
                Resources = _request.Resources,
            };
        }

        private bool Erase(int half, out string error)
        {
            if (_memory.TryEraseHalf(half, out error))
            {
                _steps.Add(Translator.TFormat($"Erase Hälfte {half} (Seiten {half * SlotPages}–{(half + 1) * SlotPages - 1})."));
                return true;
            }

            error = Translator.TFormat($"Erase Hälfte {half} fehlgeschlagen: {error}");
            return false;
        }

        private bool Commit(out string error)
        {
            if (_memory.TryCommit(out error))
            {
                _steps.Add(Translator.T("Commit 04 03 00 00 ausgeführt."));
                return true;
            }

            error = Translator.T("Commit fehlgeschlagen: ") + error;
            return false;
        }

        /// <summary>Writes a whole slot and publishes its header page only at the end.</summary>
        private bool WriteSlot(byte[] image, int startPage, int pageCount, out string error)
        {
            var end = startPage + pageCount;
            var headerPage = startPage;
            for (var page = startPage; page < end; page++)
            {
                if (page == headerPage)
                    continue;

                if (!_memory.TryWritePage(page, image.AsSpan(page * PageSize, PageSize), out error))
                {
                    error = Translator.TFormat($"Schreiben von Seite {page} fehlgeschlagen: {error}");
                    return false;
                }
            }

            if (!_memory.TryWritePage(headerPage, image.AsSpan(headerPage * PageSize, PageSize), out error))
            {
                error = Translator.TFormat($"Schreiben der Header-Seite {headerPage} fehlgeschlagen: {error}");
                return false;
            }

            _steps.Add(Translator.TFormat($"Header-Seite {headerPage} als Commit-Punkt zuletzt geschrieben."));
            return true;
        }

        private bool VerifyWhole(byte[] expected, out string error)
        {
            if (!_memory.TryReadImage(out var actual, out error))
            {
                error = Translator.T("Vollständiger Read-back fehlgeschlagen: ") + error;
                return false;
            }

            if (!actual.AsSpan().SequenceEqual(expected))
            {
                error = Translator.T("Read-back weicht bytegenau vom Zielcontainer ab");
                return false;
            }

            _steps.Add(Translator.T("Vollständiger Read-back stimmt bytegenau."));
            return true;
        }

        private bool VerifyHalf(byte[] expected, int half, out string error) =>
            VerifyHalf(expected, half, out _, out error);

        private bool VerifyHalf(byte[] expected, int half, out byte[] actualImage, out string error)
        {
            actualImage = [];
            if (!_memory.TryReadImage(out actualImage, out error))
            {
                error = Translator.T("Read-back fehlgeschlagen: ") + error;
                return false;
            }

            var start = half * ContainerConstants.SlotSize;
            if (!actualImage.AsSpan(start, ContainerConstants.SlotSize)
                    .SequenceEqual(expected.AsSpan(start, ContainerConstants.SlotSize)))
            {
                error = Translator.TFormat($"Read-back der Hälfte {half} weicht bytegenau ab");
                return false;
            }

            _steps.Add(Translator.TFormat($"Read-back der Hälfte {half} stimmt bytegenau."));
            return true;
        }

        private bool VerifyPage(int page, byte[] expected, out string error)
        {
            if (!_memory.TryReadImage(out var actual, out error))
            {
                error = Translator.T("Read-back fehlgeschlagen: ") + error;
                return false;
            }

            if (!actual.AsSpan(page * PageSize, PageSize).SequenceEqual(expected))
            {
                error = Translator.TFormat($"Read-back von Seite {page} weicht ab");
                return false;
            }

            return true;
        }

        private static bool ValidateSlot(byte[] image, int slot, out string error)
        {
            if (ProfileContainerValidator.TryValidateSlot(image, slot, out _, out var errors))
            {
                error = "";
                return true;
            }

            error = string.Join("; ", errors);
            return false;
        }

        /// <summary>
        /// SEALED exception: only the header page of the old slot changes. Payload, directories and
        /// generation stay byte-identical.
        /// </summary>
        private bool CorrectOldRole(int slot, byte[] expected, out string error)
        {
            if (!ProfileContainerRoleUpdater.TryUpdateRoles(expected, slot, SlotRole.Backup, out _, out var roleErrors))
            {
                error = string.Join("; ", roleErrors);
                return false;
            }

            var headerPage = slot * SlotPages;
            if (!_memory.TryWritePage(headerPage, expected.AsSpan(headerPage * PageSize, PageSize), out error)
                || !Commit(out error))
                return false;

            if (!VerifyPage(headerPage, expected.AsSpan(headerPage * PageSize, PageSize).ToArray(), out error))
                return false;

            _steps.Add(Translator.TFormat($"Rollenkorrektur an Slot {slot} über die SEALED-Ausnahme."));
            return true;
        }

        private bool TryRestore(byte[] image, out string error)
        {
            if (!_memory.TryEraseHalf(0, out error) || !_memory.TryEraseHalf(1, out error))
                return false;

            for (var page = 0; page < TotalPages; page++)
            {
                if (!_memory.TryWritePage(page, image.AsSpan(page * PageSize, PageSize), out error))
                    return false;
            }

            if (!_memory.TryCommit(out error) || !_memory.TryReadImage(out var restored, out error))
                return false;

            if (!restored.AsSpan().SequenceEqual(image))
            {
                error = Translator.T("Read-back der Sicherung weicht bytegenau ab");
                return false;
            }

            return true;
        }

        private void AddRelocationWarnings(IReadOnlyList<SlotRelocationEvent> diagnostics)
        {
            foreach (var item in diagnostics)
            {
                var diagnostic = ContainerDiagnosticEvent.FromRelocation(item);
                _warnings.Add(diagnostic.Message);
                _diagnostics.Add(diagnostic);
            }
        }
    }
}
