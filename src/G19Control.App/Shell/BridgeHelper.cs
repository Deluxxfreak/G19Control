using System.Diagnostics;
using System.IO;
using System.Text.Json;
using G19Control.App.Localization;

namespace G19Control.App.Shell;

/// <summary>One registry view as reported by g19bridge --status.</summary>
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
    public bool Active { get; set; }
    public bool BackupExists { get; set; }
    public string BackupPath { get; set; } = "";
    public string SavedUtc { get; set; } = "";
    public string Message { get; set; } = "";
    public Dictionary<string, BridgeViewStatus> Views { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

internal sealed class BridgeResult
{
    public bool Ok { get; set; }
    public string Message { get; set; } = "";
    public BridgeStatus Status { get; set; } = new();
    public string RequestId { get; set; } = "";
}

internal sealed class BridgeDecision
{
    public int Version { get; set; } = 1;
    public bool Asked { get; set; }
    public bool Enabled { get; set; }
    public string Source { get; set; } = "";
    public string DecidedUtc { get; set; } = "";
}

/// <summary>
/// Client for the dedicated elevated helper. The app itself never requests or holds admin rights:
/// status is a plain read-only process call, changes delegate the UAC prompt to g19bridge.exe.
/// </summary>
internal static class BridgeHelper
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    public static string HelperPath => Path.Combine(AppContext.BaseDirectory, "g19bridge.exe");
    public static bool IsAvailable => File.Exists(HelperPath);

    /// <summary>The portable ZIP carries a marker; an installed copy must not ask again.</summary>
    public static bool IsPortable => File.Exists(Path.Combine(AppContext.BaseDirectory, "PORTABLE"));

    private static string DecisionPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "G19Control", "BridgeDecision.json");

    public static BridgeDecision? ReadDecision()
    {
        if (!File.Exists(DecisionPath))
            return null;
        try
        {
            return JsonSerializer.Deserialize<BridgeDecision>(File.ReadAllText(DecisionPath), Json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static void WriteDecision(bool enabled, string source)
    {
        var decision = new BridgeDecision
        {
            Asked = true,
            Enabled = enabled,
            Source = source,
            DecidedUtc = DateTimeOffset.UtcNow.ToString("o"),
        };
        Directory.CreateDirectory(Path.GetDirectoryName(DecisionPath)!);
        var temporary = DecisionPath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(decision, Json));
        File.Move(temporary, DecisionPath, overwrite: true);
    }

    public static BridgeResult? Status() => Run("status");

    public static BridgeResult? SetEnabled(bool enabled) => Run(enabled ? "enable" : "disable");

    private static BridgeResult? Run(string action)
    {
        if (!IsAvailable)
            return null;

        var start = new ProcessStartInfo(HelperPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(action);

        using var process = Process.Start(start);
        if (process is null)
            return new BridgeResult { Ok = false, Message = UiLanguage.T("g19bridge konnte nicht gestartet werden.") };

        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();

        var json = output.Split('\n').Select(line => line.Trim())
            .LastOrDefault(line => line.StartsWith("{", StringComparison.Ordinal));
        if (json is null)
        {
            return new BridgeResult
            {
                Ok = false,
                Message = string.IsNullOrWhiteSpace(error) ? UiLanguage.T("g19bridge lieferte kein Ergebnis.") : error.Trim(),
            };
        }

        return JsonSerializer.Deserialize<BridgeResult>(json, Json);
    }
}
