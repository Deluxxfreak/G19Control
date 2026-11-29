using System.Text.Json;
using G19Control.Localization;
using Microsoft.Win32;

namespace G19Control.Bridge;

/// <summary>
/// Shared bridge integration logic. The elevated helper (g19bridge.exe) and the installer
/// (g19install.exe) compile this same file, so backup, verification and rollback cannot drift.
/// Only the two ServerBinary default values of one CLSID are ever touched.
/// </summary>
internal static class BridgeRegistryLayout
{
    public const string Clsid = "{FE750200-B72E-11d9-829B-0050DA1A72D3}";
    public const string X86SubKey =
        @"SOFTWARE\WOW6432Node\Classes\CLSID\{FE750200-B72E-11d9-829B-0050DA1A72D3}\ServerBinary";
    public const string X64SubKey =
        @"SOFTWARE\Classes\CLSID\{FE750200-B72E-11d9-829B-0050DA1A72D3}\ServerBinary";

    public static readonly string[] ViewNames = ["x86", "x64"];

    public static string SubKey(string view) => view switch
    {
        "x86" => X86SubKey,
        "x64" => X64SubKey,
        _ => throw new ArgumentException(Translator.T("Unbekannter Registry-View: ") + view, nameof(view)),
    };

    public static RegistryView ViewFor(string view) => view switch
    {
        "x86" => RegistryView.Registry32,
        "x64" => RegistryView.Registry64,
        _ => throw new ArgumentException(Translator.T("Unbekannter Registry-View: ") + view, nameof(view)),
    };
}

/// <summary>All filesystem locations used by the bridge. Paths are injectable for tests.</summary>
internal sealed record BridgePaths(string ProgramData, string AppData, string BridgeDirectory)
{
    public string DataDir => Path.Combine(ProgramData, "G19Control");

    /// <summary>Backup and current state; written only by the elevated helper.</summary>
    public string StatePath => Path.Combine(DataDir, "BridgeState.json");

    /// <summary>Result of the last elevated request; written only by the elevated helper.</summary>
    public string ResultPath => Path.Combine(DataDir, "BridgeResult.json");

    /// <summary>The portable/installed first-start decision; writable without admin rights.</summary>
    public string DecisionPath => Path.Combine(AppData, "G19Control", "BridgeDecision.json");

    public string X86Dll => Path.Combine(BridgeDirectory, "x86", "LgLcdApi.dll");
    public string X64Dll => Path.Combine(BridgeDirectory, "x64", "LgLcdApi.dll");

    public string Dll(string view) => view switch
    {
        "x86" => X86Dll,
        "x64" => X64Dll,
        _ => throw new ArgumentException(Translator.T("Unbekannter Registry-View: ") + view, nameof(view)),
    };

    public static BridgePaths Default => new(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Path.Combine(AppContext.BaseDirectory, "Bridge"));
}

internal sealed class BridgeDecision
{
    public int Version { get; set; } = 1;
    public bool Asked { get; set; }
    public bool Enabled { get; set; }
    public string Source { get; set; } = "";
    public string DecidedUtc { get; set; } = "";
}

internal static class BridgeDecisionStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public static BridgeDecision? Read(BridgePaths paths) => BridgeJson.Read<BridgeDecision>(paths.DecisionPath, Json);

    public static void Write(BridgePaths paths, bool enabled, string source)
    {
        var decision = new BridgeDecision
        {
            Asked = true,
            Enabled = enabled,
            Source = source,
            DecidedUtc = DateTimeOffset.UtcNow.ToString("o"),
        };
        BridgeJson.Write(paths.DecisionPath, decision, Json);
    }
}

internal sealed class BridgeViewState
{
    /// <summary>Original ServerBinary value; null means the value did not exist.</summary>
    public string? Original { get; set; }

    /// <summary>Bridge DLL written by G19Control; recorded so later checks can detect changes.</summary>
    public string Bridge { get; set; } = "";
}

internal sealed class BridgeState
{
    public int Version { get; set; } = 1;
    public bool Enabled { get; set; }
    public string SavedUtc { get; set; } = "";
    public string BackupPath { get; set; } = "";
    public Dictionary<string, BridgeViewState> Views { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
}

internal sealed class BridgeViewStatus
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public string Expected { get; set; } = "";
    public bool IsBridgeValue { get; set; }
    public bool MatchesExpected { get; set; }
}

internal sealed class BridgeStatus
{
    public int Version { get; set; } = 1;
    public bool Active { get; set; }
    public bool BackupExists { get; set; }
    public string BackupPath { get; set; } = "";
    public string SavedUtc { get; set; } = "";
    public string Message { get; set; } = "";
    public Dictionary<string, BridgeViewStatus> Views { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
}

internal sealed class BridgeResult
{
    public bool Ok { get; set; }
    public string Message { get; set; } = "";
    public BridgeStatus Status { get; set; } = new();
    public string RequestId { get; set; } = "";
}

internal static class BridgeJson
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public static T? Read<T>(string path, JsonSerializerOptions? options = null) where T : class
    {
        if (!File.Exists(path))
            return null;
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), options ?? Options);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static void Write<T>(string path, T value, JsonSerializerOptions? options = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(value, options ?? Options));
        File.Move(temporary, path, overwrite: true);
    }
}

/// <summary>Small registry seam so scenarios can exercise enable/disable/rollback without HKLM.</summary>
internal interface IBridgeRegistry
{
    string? Read(string subKey, RegistryView view);
    void Write(string subKey, RegistryView view, string value);
    void Delete(string subKey, RegistryView view);
}

internal sealed class WindowsBridgeRegistry : IBridgeRegistry
{
    public string? Read(string subKey, RegistryView view)
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
        using var key = root.OpenSubKey(subKey);
        return key?.GetValue("", null) as string;
    }

    public void Write(string subKey, RegistryView view, string value)
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
        using var key = root.CreateSubKey(subKey);
        if (key is null)
            throw new InvalidOperationException(Translator.T("Registry-Schlüssel konnte nicht geöffnet werden: HKLM\\") + subKey);
        key.SetValue("", value, RegistryValueKind.String);
    }

    public void Delete(string subKey, RegistryView view)
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
        using var key = root.OpenSubKey(subKey, writable: true);
        if (key is null || !key.GetValueNames().Contains(""))
            return;
        key.DeleteValue("");
    }
}

/// <summary>
/// Activates or deactivates the LGS applet bridge. Every change is snapshotted first, verified
/// afterwards and rolled back in full if either architecture fails.
/// </summary>
internal sealed class BridgeController
{
    private readonly BridgePaths _paths;
    private readonly IBridgeRegistry _registry;
    private readonly Action<string>? _log;

    public BridgeController(BridgePaths paths, IBridgeRegistry registry, Action<string>? log = null)
    {
        _paths = paths;
        _registry = registry;
        _log = log;
    }

    public BridgeStatus Status()
    {
        var status = new BridgeStatus { BackupPath = _paths.StatePath };
        foreach (var view in BridgeRegistryLayout.ViewNames)
        {
            var expected = _paths.Dll(view);
            var value = _registry.Read(BridgeRegistryLayout.SubKey(view), BridgeRegistryLayout.ViewFor(view)) ?? "";
            status.Views[view] = new BridgeViewStatus
            {
                Key = @"HKLM\" + BridgeRegistryLayout.SubKey(view),
                Value = value,
                Expected = expected,
                IsBridgeValue = IsBridgeValue(value, expected),
                MatchesExpected = SamePath(value, expected),
            };
        }

        status.Active = status.Views.Values.All(view => view.IsBridgeValue);
        var state = ReadState();
        if (state is not null)
        {
            status.BackupExists = true;
            status.SavedUtc = state.SavedUtc;
            status.BackupPath = string.IsNullOrWhiteSpace(state.BackupPath) ? _paths.StatePath : state.BackupPath;
        }

        status.Message = status.Active
            ? state is null
                ? Translator.T("Aktiv (ohne gespeicherte Sicherung)")
                : state.Enabled ? Translator.T("Aktiv") : Translator.T("Aktiv – Registrierung weicht vom gespeicherten Zustand ab")
            : state?.Enabled == true
                ? Translator.T("Inaktiv – Registrierung weicht vom gespeicherten Zustand ab")
                : Translator.T("Inaktiv");
        return status;
    }

    public BridgeResult Enable() => Change(enable: true);

    public BridgeResult Disable() => Change(enable: false);

    private BridgeResult Change(bool enable)
    {
        var snapshot = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var view in BridgeRegistryLayout.ViewNames)
            snapshot[view] = _registry.Read(BridgeRegistryLayout.SubKey(view), BridgeRegistryLayout.ViewFor(view));

        var status = Status();
        var state = ReadState();

        if (enable)
        {
            if (status.Active)
            {
                if (state is null)
                    return Fail(Translator.T("Die Bridge ist bereits aktiv, aber ohne Sicherung. Eine spätere Deaktivierung wäre nicht möglich."), status);
                if (state.Enabled)
                    return Ok(Translator.T("Die Bridge ist bereits aktiv."), status);
                return Fail(Translator.T("Die Registrierung weicht vom gespeicherten Zustand ab. Fremde Werte werden nicht überschrieben."), status);
            }

            if (state is null)
            {
                foreach (var view in BridgeRegistryLayout.ViewNames)
                {
                    if (!IsAcceptableOriginal(snapshot[view]))
                        return Fail(Translator.TFormat($"Fremder Registry-Wert in {view}: {snapshot[view]}. Es wird nichts überschrieben."), status);
                }

                state = new BridgeState
                {
                    Enabled = false,
                    SavedUtc = DateTimeOffset.UtcNow.ToString("o"),
                    BackupPath = _paths.StatePath,
                };
                foreach (var view in BridgeRegistryLayout.ViewNames)
                    state.Views[view] = new BridgeViewState
                    {
                        Original = NullIfEmpty(snapshot[view]),
                        Bridge = _paths.Dll(view),
                    };
                WriteState(state);
                Log(Translator.T("Sicherung vorhandener Registry-Werte angelegt: ") + _paths.StatePath);
            }
            else if (state.Enabled)
            {
                return Fail(Translator.T("Gespeichert ist aktiv, die Registrierung ist aber inaktiv. Bitte zuerst deaktivieren."), status);
            }
            else
            {
                foreach (var view in BridgeRegistryLayout.ViewNames)
                {
                    if (!SameValue(snapshot[view], state.Views[view].Original))
                        return Fail(Translator.TFormat($"{view}-Wert wurde zwischenzeitlich geändert. Fremde Werte werden nicht überschrieben."), status);
                }
            }

            foreach (var view in BridgeRegistryLayout.ViewNames)
            {
                if (!File.Exists(_paths.Dll(view)))
                    return Fail(Translator.T("Brücken-DLL fehlt: ") + _paths.Dll(view), status);
            }

            try
            {
                foreach (var view in BridgeRegistryLayout.ViewNames)
                {
                    var target = _paths.Dll(view);
                    WriteAndVerify(view, target);
                    Log(Translator.TFormat($"{view}-Registrierung gesetzt und geprüft: {target}"));
                }

                var final = Status();
                if (!final.Active || !final.Views.Values.All(view => view.MatchesExpected))
                    throw new InvalidOperationException(Translator.T("Die Registrierung konnte nicht vollständig verifiziert werden."));

                state.Enabled = true;
                WriteState(state);
                return Ok(Translator.T("Bridge aktiviert und beide Registry-Views verifiziert."), final);
            }
            catch (Exception ex)
            {
                return Rollback(snapshot, ex);
            }
        }

        if (state is null)
        {
            return status.Active
                ? Fail(Translator.T("Die Bridge ist aktiv, aber es existiert keine Sicherung. Deaktivierung verweigert."), status)
                : Ok(Translator.T("Die Bridge ist bereits inaktiv; es gab keine Registry-Änderung."), status);
        }

        if (!status.Active && !state.Enabled)
            return Ok(Translator.T("Die Bridge ist bereits inaktiv."), status);

        foreach (var view in BridgeRegistryLayout.ViewNames)
        {
            if (!SameValue(snapshot[view], state.Views[view].Bridge))
                return Fail(Translator.TFormat($"{view}-Wert wurde zwischenzeitlich geändert. Fremde Werte werden nicht überschrieben."), status);
        }

        try
        {
            foreach (var view in BridgeRegistryLayout.ViewNames)
            {
                Restore(view, state.Views[view].Original);
                var current = _registry.Read(BridgeRegistryLayout.SubKey(view), BridgeRegistryLayout.ViewFor(view));
                if (!SameValue(current, state.Views[view].Original))
                    throw new InvalidOperationException(Translator.TFormat($"{view}-Wert wurde nach dem Wiederherstellen nicht bestätigt."));
                Log($"{view}-Originalwert wiederhergestellt: {state.Views[view].Original ?? "( leer )"}");
            }

            var final = Status();
            if (final.Active)
                throw new InvalidOperationException(Translator.T("Nach der Deaktivierung ist weiterhin eine Brücke registriert."));

            state.Enabled = false;
            WriteState(state);
            return Ok(Translator.T("Bridge deaktiviert; beide Originalwerte wiederhergestellt und verifiziert."), final);
        }
        catch (Exception ex)
        {
            return Rollback(snapshot, ex);
        }
    }

    private BridgeResult Rollback(Dictionary<string, string?> snapshot, Exception error)
    {
        var problems = new List<string>();
        foreach (var view in BridgeRegistryLayout.ViewNames)
        {
            try
            {
                var before = _registry.Read(BridgeRegistryLayout.SubKey(view), BridgeRegistryLayout.ViewFor(view));
                // An unsuccessfully written side already holds its original value; leave it alone.
                if (SameValue(before, snapshot[view]))
                    continue;
                Restore(view, snapshot[view]);
                var current = _registry.Read(BridgeRegistryLayout.SubKey(view), BridgeRegistryLayout.ViewFor(view));
                if (!SameValue(current, snapshot[view]))
                    problems.Add(view + Translator.T(": Wert nach Rücksetzung abweichend"));
            }
            catch (Exception ex)
            {
                problems.Add(view + ": " + ex.Message);
            }
        }

        var status = Status();
        var message = problems.Count == 0
            ? error.Message + Translator.T(" Beide Registry-Views wurden auf den Ausgangszustand zurückgesetzt.")
            : error.Message + Translator.T(" Rücksetzung unvollständig: ") + string.Join("; ", problems);
        Log(message);
        return new BridgeResult { Ok = false, Message = message, Status = status };
    }

    private void WriteAndVerify(string view, string value)
    {
        var subKey = BridgeRegistryLayout.SubKey(view);
        var registryView = BridgeRegistryLayout.ViewFor(view);
        _registry.Write(subKey, registryView, value);
        var readBack = _registry.Read(subKey, registryView);
        if (!SameValue(readBack, value))
            throw new InvalidOperationException(Translator.TFormat($"{view}-Wert wurde nach dem Schreiben nicht bestätigt."));
    }

    private void Restore(string view, string? value)
    {
        var subKey = BridgeRegistryLayout.SubKey(view);
        var registryView = BridgeRegistryLayout.ViewFor(view);
        if (string.IsNullOrWhiteSpace(value))
            _registry.Delete(subKey, registryView);
        else
            _registry.Write(subKey, registryView, value);
    }

    private BridgeState? ReadState() => BridgeJson.Read<BridgeState>(_paths.StatePath);

    private void WriteState(BridgeState state) => BridgeJson.Write(_paths.StatePath, state);

    private void Log(string message) => _log?.Invoke(message);

    private static BridgeResult Ok(string message, BridgeStatus status) =>
        new() { Ok = true, Message = message, Status = status };

    private static BridgeResult Fail(string message, BridgeStatus status) =>
        new() { Ok = false, Message = message, Status = status };

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    /// Only an absent value, the original Logitech LGS registration or our own bridge may be
    /// replaced. Any other DLL (even one with the same file name) is foreign and is left alone.
    /// </summary>
    private static bool IsAcceptableOriginal(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return true;
        if (!value.EndsWith("LgLcdApi.dll", StringComparison.OrdinalIgnoreCase))
            return false;
        return value.Contains("Logitech", StringComparison.OrdinalIgnoreCase)
            || value.Contains("G19Control", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsBridgeValue(string? value, string expected)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            !value.EndsWith("LgLcdApi.dll", StringComparison.OrdinalIgnoreCase))
            return false;
        if (SamePath(value, expected))
            return true;
        // A manually configured bridge (as used by the native proof) still counts as active.
        return value.Contains("G19Control", StringComparison.OrdinalIgnoreCase);
    }

    private static bool SameValue(string? left, string? right) =>
        string.Equals(NullIfEmpty(left) ?? "", NullIfEmpty(right) ?? "", StringComparison.OrdinalIgnoreCase)
        || SamePath(left, right);

    private static bool SamePath(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;
        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
