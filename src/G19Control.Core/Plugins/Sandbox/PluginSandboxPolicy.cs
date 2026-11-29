using G19Control.Localization;
using System.Security.Cryptography;
using System.Text;
using G19Control.Core.Interop.Sandbox;
using G19Control.Core.Plugins.Python;

namespace G19Control.Core.Plugins.Sandbox;

/// <summary>
/// Host-owned policy for one plugin. Nothing in this object is exposed to plugin code; it only
/// describes the sandbox the host is willing to create. Defaults are deliberately conservative:
/// CPU and commit limits stay off until they have been measured for real workers.
/// </summary>
public sealed class PluginSandboxPolicy
{
    private PluginSandboxPolicy(
        string pluginId,
        string profileName,
        string displayName,
        string dataDirectory,
        string privateTemp,
        IReadOnlyList<string> mediaRoots,
        IReadOnlyDictionary<string, string> environment)
    {
        PluginId = pluginId;
        ProfileName = profileName;
        DisplayName = displayName;
        DataDirectory = dataDirectory;
        PrivateTemp = privateTemp;
        MediaRoots = mediaRoots;
        Environment = environment;
    }

    public string PluginId { get; }

    public string ProfileName { get; }

    public string DisplayName { get; }

    public string DataDirectory { get; }

    public string PrivateTemp { get; }

    public IReadOnlyList<string> MediaRoots { get; }

    public IReadOnlyDictionary<string, string> Environment { get; }

    public PluginJobLimits Limits { get; init; } = new();

    public int MaxMessagesPerSecond { get; init; } = 120;

    public int MaxParallelRequests { get; init; } = 32;

    public int MaxJsonDepth { get; init; } = 32;

    public int MaxPendingCallbacks { get; init; } = 256;

    public TimeSpan RpcTimeout { get; init; } = TimeSpan.FromSeconds(5);

    public static PluginSandboxPolicy ForPlugin(string pluginId, string scriptDirectory)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
            throw new ArgumentException(Translator.T("Plugin-ID fehlt."), nameof(pluginId));

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pluginId)));
        var safeId = new string(pluginId.Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_').ToArray());
        if (safeId.Length > 32)
            safeId = safeId[..32];
        safeId += "_" + hash[..12];

        var appData = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData);
        var controlRoot = Path.Combine(appData, "G19Control");
        var dataDirectory = Path.Combine(controlRoot, "plugin-data", safeId);
        var privateTemp = Path.Combine(dataDirectory, "tmp");
        var sharedMedia = Path.Combine(controlRoot, "media");

        var roots = new[]
        {
            Path.GetFullPath(scriptDirectory),
            Path.GetFullPath(dataDirectory),
            Path.GetFullPath(sharedMedia),
        };

        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["SystemRoot"] = System.Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows",
            ["SystemDrive"] = System.Environment.GetEnvironmentVariable("SystemDrive") ?? "C:",
            ["TEMP"] = privateTemp,
            ["TMP"] = privateTemp,
            ["PYTHONPATH"] = HelperFolder,
            ["PYTHONUNBUFFERED"] = "1",
            ["PYTHONDONTWRITEBYTECODE"] = "1",
            ["PYTHONIOENCODING"] = "utf-8",
        };

        var displayName = "G19Control " + safeId;
        return new PluginSandboxPolicy(
            pluginId,
            "g19_" + hash[..16].ToLowerInvariant(),
            displayName,
            dataDirectory,
            privateTemp,
            roots,
            environment);
    }

    private static string HelperFolder => PythonPluginInfrastructure.HelperFolder;

    /// <summary>
    /// Whitelist-only environment block. The inherited user environment, especially USERPROFILE,
    /// APPDATA and PATH, is never passed through.
    /// </summary>
    public string BuildEnvironmentBlock(string interpreterPath)
    {
        var interpreterDirectory = Path.GetDirectoryName(Path.GetFullPath(interpreterPath))
            ?? throw new ArgumentException(Translator.T("Interpreterpfad hat kein Verzeichnis."), nameof(interpreterPath));
        var system32 = Path.Combine(
            System.Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows", "System32");
        var variables = new Dictionary<string, string>(Environment, StringComparer.OrdinalIgnoreCase)
        {
            ["PATH"] = string.Join(Path.PathSeparator,
                system32, interpreterDirectory, HelperFolder),
        };

        var block = new StringBuilder();
        foreach (var pair in variables)
            block.Append(pair.Key).Append('=').Append(pair.Value).Append('\0');
        block.Append('\0');
        return block.ToString();
    }
}
