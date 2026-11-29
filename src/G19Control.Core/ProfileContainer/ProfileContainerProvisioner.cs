using G19Control.Localization;
using G19Control.Core.Devices;

namespace G19Control.Core.ProfileContainer;

/// <summary>
/// First-time provisioning for a device that does not yet contain a valid container. The complete
/// image is validated on the host, the current 64 KiB is backed up byte-exactly, both erase halves
/// are written in crash-safe order, and the final state is verified byte-by-byte. An existing valid
/// container is never overwritten by this path; updates belong to <see cref="ProfileContainerSyncService"/>.
/// </summary>
public sealed class ProfileContainerProvisioner
{
    private readonly IOnboardMemoryAccess _memory;

    public ProfileContainerProvisioner(IOnboardMemoryAccess memory)
    {
        _memory = memory ?? throw new ArgumentNullException(nameof(memory));
    }

    public ContainerSyncResult Provision(byte[] image, ContainerSyncRequest request)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(request);
        return new Run(_memory, image, request).Execute();
    }

    private sealed class Run
    {
        private const int PageSize = ContainerConstants.PageSize;
        private const int SlotPages = ContainerConstants.SlotPages;
        private const int TotalPages = ContainerConstants.TotalPages;

        private readonly IOnboardMemoryAccess _memory;
        private readonly byte[] _target;
        private readonly ContainerSyncRequest _request;
        private readonly List<string> _steps = [];
        private readonly List<string> _warnings = [];
        private readonly List<ContainerDiagnosticEvent> _diagnostics = [];

        private byte[]? _backup;
        private byte[] _containerUuid = new byte[16];
        private string? _recoveryPath;
        private bool _writesStarted;
        private ContainerMode? _mode;
        private uint? _generation;

        public Run(IOnboardMemoryAccess memory, byte[] target, ContainerSyncRequest request)
        {
            _memory = memory;
            _target = target;
            _request = request;
        }

        public ContainerSyncResult Execute()
        {
            if (_target.Length != ContainerConstants.TotalSize)
                return Fail(Translator.TFormat($"Das Zielabbild hat {_target.Length} Bytes statt {ContainerConstants.TotalSize}."));

            if (!_memory.TryReadImage(out var current, out var readError))
                return Fail(Translator.T("Onboard-Speicher konnte nicht gelesen werden: ") + readError);

            if (current.Length != ContainerConstants.TotalSize)
                return Fail($"Read-back lieferte {current.Length} Bytes statt {ContainerConstants.TotalSize}");

            _backup = current.ToArray();
            _steps.Add(Translator.T("Vollständiger Read-back des aktuellen Speichers (64 KiB)."));

            // First provisioning must never destroy an existing valid generation.
            if (ProfileContainerLoader.TryLoad(current, out var currentLoad, out _)
                && currentLoad?.Selected is not null)
            {
                return Fail(Translator.T("Auf dem Gerät ist bereits ein gültiger Container vorhanden; ")
                            + Translator.T("die Erstinbetriebnahme wurde abgebrochen. Nutze den normalen Sync."));
            }

            if (!ProfileContainerLoader.TryLoad(_target, out var targetLoad, out var targetError)
                || targetLoad?.Selected is null)
            {
                return Fail(Translator.T("Das Zielabbild ist kein gültiger Container: ") + (targetError ?? Translator.T("unbekannter Fehler")));
            }

            var targetHeader = targetLoad.Selected.Header;
            var mode = (ContainerMode)targetHeader.Mode;
            _mode = mode;
            _generation = targetHeader.Generation;
            _containerUuid = targetHeader.ContainerUuid.ToArray();

            var slotError = mode == ContainerMode.AB
                ? ValidateSlot(_target, 0) ?? ValidateSlot(_target, 1)
                : ValidateSlot(_target, 0);
            if (slotError is not null)
                return Fail(Translator.T("Das Zielabbild ist nicht vollständig gültig: ") + slotError);

            var requestedPath = _request.RecoveryPath
                ?? ProfileContainerRecovery.CreateTimestampedPath(_request.TimestampUtc);
            if (!ProfileContainerRecovery.TrySave(_backup, requestedPath, out _recoveryPath, out var saveError))
                return Fail(saveError);

            _steps.Add(Translator.T("Bytegenaue Host-Sicherung: ") + _recoveryPath);
            _writesStarted = true;

            var expected = _target.ToArray();
            var writeError = "";

            switch (mode)
            {
                case ContainerMode.AB:
                    // Slot B first: page 0 still carries no valid header while the upper half is written.
                    if (!Erase(1, out writeError)
                        || !WriteSlot(expected, SlotPages, SlotPages, out writeError)
                        || !Commit(out writeError)
                        || !VerifyHalf(expected, 1, out var afterB, out writeError)
                        || !ValidateSlotImage(afterB, 1, out writeError))
                        return Fail(writeError);
                    _steps.Add(Translator.T("Slot B vollständig geschrieben, committet, zurückgelesen und validiert."));

                    var invalid = new byte[PageSize];
                    Array.Fill(invalid, (byte)0xFF);
                    if (!_memory.TryWritePage(0, invalid, out writeError)
                        || !Commit(out writeError)
                        || !VerifyPage(0, invalid, out writeError))
                        return Fail(writeError);
                    _steps.Add(Translator.T("Seite 0 für die Dauer der Erstinbetriebnahme invalidiert (0xFF)."));

                    if (!Erase(0, out writeError)
                        || !WriteSlot(expected, 0, SlotPages, out writeError)
                        || !Commit(out writeError)
                        || !VerifyHalf(expected, 0, out writeError))
                        return Fail(writeError);
                    _steps.Add(Translator.T("Slot A vollständig geschrieben, committet und zurückgelesen."));
                    break;

                case ContainerMode.Single:
                    if (!Erase(0, out writeError)
                        || !Erase(1, out writeError)
                        || !WriteSlot(expected, 0, TotalPages, out writeError)
                        || !Commit(out writeError))
                        return Fail(writeError);
                    _steps.Add(Translator.T("Single-Container vollständig geschrieben und committet."));
                    break;

                default:
                    return Fail(Translator.TFormat($"Unbekannter Containermodus {targetHeader.Mode}."));
            }

            if (!VerifyWhole(expected, out writeError))
                return Fail(writeError);

            if (!_memory.TryReadImage(out var final, out var finalReadError))
                return Fail(Translator.T("Finaler Read-back fehlgeschlagen: ") + finalReadError);

            if (!ProfileContainerLoader.TryLoad(final, out var finalLoad, out var finalLoadError)
                || finalLoad?.Selected is null)
                return Fail(Translator.T("Finale Validierung fehlgeschlagen: ") + finalLoadError);

            var finalHeader = finalLoad.Selected.Header;
            if (finalHeader.Generation != targetHeader.Generation || finalHeader.Mode != targetHeader.Mode)
                return Fail(Translator.TFormat($"Finaler Container hat Generation {finalHeader.Generation} und Modus ")
                            + $"{finalHeader.Mode}, erwartet {targetHeader.Generation}/{targetHeader.Mode}.");

            _steps.Add(Translator.T("Finaler Read-back, Byte-Vergleich und Loader-Auswahl: OK."));
            return new ContainerSyncResult
            {
                Success = true,
                Mode = mode,
                Generation = targetHeader.Generation,
                WrittenImage = expected,
                RecoveryPath = _recoveryPath,
                Steps = _steps.ToArray(),
                Warnings = _warnings.ToArray(),
                Diagnostics = WithOutcome(
                    ContainerDiagnosticKind.SyncSucceeded,
                    Translator.T("Erstinbetriebnahme erfolgreich abgeschlossen.")),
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
                    _warnings.Add(Translator.T("Erstinbetriebnahme fehlgeschlagen; der Onboard-Zustand wurde ")
                                  + Translator.T("aus der Sicherung wiederhergestellt."));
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
                Restored = restored,
                RollbackError = rollbackError,
                RecoveryPath = _recoveryPath,
                Steps = _steps.ToArray(),
                Warnings = _warnings.ToArray(),
                Diagnostics = WithOutcome(
                    rollbackError is not null
                        ? ContainerDiagnosticKind.RollbackFailed
                        : ContainerDiagnosticKind.SyncFailed,
                    failure),
            };
        }

        private IReadOnlyList<ContainerDiagnosticEvent> WithOutcome(
            ContainerDiagnosticKind kind, string message)
        {
            if (!_diagnostics.Any(item => item.Kind is ContainerDiagnosticKind.SyncSucceeded
                    or ContainerDiagnosticKind.SyncFailed or ContainerDiagnosticKind.RollbackFailed))
            {
                _diagnostics.Add(new ContainerDiagnosticEvent(
                    kind,
                    _request.TimestampUtc,
                    UuidUtil.ToCanonical(_containerUuid),
                    _generation ?? 0,
                    0,
                    0,
                    message));
            }

            return _diagnostics.ToArray();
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
            for (var page = startPage; page < end; page++)
            {
                if (page == startPage)
                    continue;

                if (!_memory.TryWritePage(page, image.AsSpan(page * PageSize, PageSize), out error))
                {
                    error = Translator.TFormat($"Schreiben von Seite {page} fehlgeschlagen: {error}");
                    return false;
                }
            }

            if (!_memory.TryWritePage(startPage, image.AsSpan(startPage * PageSize, PageSize), out error))
            {
                error = Translator.TFormat($"Schreiben der Header-Seite {startPage} fehlgeschlagen: {error}");
                return false;
            }

            _steps.Add(Translator.TFormat($"Header-Seite {startPage} als Commit-Punkt zuletzt geschrieben."));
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

        private bool ValidateSlotImage(byte[] image, int slot, out string error)
        {
            if (ProfileContainerValidator.TryValidateSlot(image, slot, out _, out var errors))
            {
                error = "";
                return true;
            }

            error = string.Join("; ", errors);
            return false;
        }

        private static string? ValidateSlot(byte[] image, int slot) =>
            ProfileContainerValidator.TryValidateSlot(image, slot, out _, out var errors)
                ? null
                : string.Join("; ", errors);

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
    }
}
