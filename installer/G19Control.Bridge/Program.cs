using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Text.Json;
using G19Control.Localization;

namespace G19Control.Bridge;

/// <summary>
/// Elevated system-integration helper for the optional LGS applet bridge. Status is read-only
/// and never elevated; only --enable/--disable request administrator rights, and only when
/// they are actually called.
/// </summary>
internal static class Program
{
    private const string Version = "1.0.1";

    private static int Main(string[] args)
    {
        try
        {
            var options = ParseOptions(args);
            Translator.Initialize(options.Get("language"));
            var command = args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal)
                ? args[0].ToLowerInvariant()
                : "";

            if (options.Has("status"))
                return Status(options);
            if (options.Has("enable"))
                return Change(args, options, enable: true);
            if (options.Has("disable"))
                return Change(args, options, enable: false);
            if (command is "" or "help" || options.Has("help"))
            {
                Help();
                return 0;
            }
            if (command == "version")
            {
                Console.WriteLine(Version);
                return 0;
            }
            if (command == "status")
                return Status(options);
            if (command == "enable")
                return Change(args, options, enable: true);
            if (command == "disable")
                return Change(args, options, enable: false);

            Console.Error.WriteLine(Translator.T("Unbekannter Befehl: ") + command);
            Help();
            return 2;
        }
        catch (Exception ex)
        {
            Console.WriteLine(JsonSerializer.Serialize(new BridgeResult
            {
                Ok = false,
                Message = ex.GetType().Name + ": " + ex.Message,
            }, BridgeJson.Options));
            return 1;
        }
    }

    private static int Status(Options options)
    {
        var paths = Paths(options);
        var status = new BridgeController(paths, new WindowsBridgeRegistry()).Status();
        Console.WriteLine(JsonSerializer.Serialize(new BridgeResult
        {
            Ok = true,
            Message = status.Message,
            Status = status,
            RequestId = options.Get("result-id") ?? "",
        }, BridgeJson.Options));
        return 0;
    }

    private static int Change(string[] args, Options options, bool enable)
    {
        var requestId = options.Get("result-id") ?? Guid.NewGuid().ToString("N");

        if (!IsAdministrator() && !options.Has("elevated-child"))
        {
            var childArgs = args.ToList();
            if (!options.Has("result-id"))
            {
                childArgs.Add("--result-id");
                childArgs.Add(requestId);
            }
            childArgs.Add("--elevated-child");
            return Elevate(childArgs.ToArray(), requestId);
        }

        var paths = Paths(options);
        var controller = new BridgeController(paths, new WindowsBridgeRegistry(), message =>
            Console.WriteLine("[g19bridge] " + message));
        var result = enable ? controller.Enable() : controller.Disable();
        result.RequestId = requestId;

        // A runas child cannot share redirected standard streams, so the exact result is also
        // written to disk for the non-elevated parent and the settings UI to read.
        BridgeJson.Write(paths.ResultPath, result);
        Console.WriteLine(JsonSerializer.Serialize(result, BridgeJson.Options));
        return result.Ok ? 0 : 1;
    }

    private static int Elevate(string[] childArgs, string requestId)
    {
        var executable = Environment.ProcessPath;
        if (executable is null)
        {
            Console.Error.WriteLine(Translator.T("Elevation nicht möglich: Prozesspfad unbekannt."));
            return 2;
        }

        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = true,
            Verb = "runas",
        };
        foreach (var argument in childArgs)
            start.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(start);
            if (process is null)
                return 2;
            process.WaitForExit();

            var result = ReadResult(requestId);
            if (result is not null)
            {
                Console.WriteLine(JsonSerializer.Serialize(result, BridgeJson.Options));
                return result.Ok ? 0 : 1;
            }
            return process.ExitCode;
        }
        catch (Win32Exception ex)
        {
            Console.WriteLine(JsonSerializer.Serialize(new BridgeResult
            {
                Ok = false,
                Message = Translator.T("Administratorrechte wurden nicht gewährt: ") + ex.Message,
                RequestId = requestId,
            }, BridgeJson.Options));
            return 2;
        }
    }

    private static BridgeResult? ReadResult(string requestId)
    {
        var result = BridgeJson.Read<BridgeResult>(BridgePaths.Default.ResultPath);
        return result is not null &&
               string.Equals(result.RequestId, requestId, StringComparison.Ordinal)
            ? result
            : null;
    }

    private static BridgePaths Paths(Options options)
    {
        var bridgeDirectory = options.Get("bridge-dir")
            ?? Path.Combine(AppContext.BaseDirectory, "Bridge");
        return new BridgePaths(
            options.Get("program-data")
                ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            options.Get("appdata")
                ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            bridgeDirectory);
    }

    private static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static Options ParseOptions(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            var argument = args[i];
            if (!argument.StartsWith("--", StringComparison.Ordinal))
                continue;
            var separator = argument.IndexOf('=');
            if (separator > 2)
                values[argument[2..separator]] = argument[(separator + 1)..];
            else if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                values[argument[2..]] = args[++i];
            else
                values[argument[2..]] = "true";
        }
        return new Options(values);
    }

    private static void Help()
    {
        Console.WriteLine("""
            G19Control 1.0 LGS-Applet-Bridge-Helper (g19bridge)

            Usage:
              g19bridge status   [--bridge-dir DIR] [--program-data DIR] [--appdata DIR]
              g19bridge enable   [--bridge-dir DIR] [--program-data DIR] [--appdata DIR]
              g19bridge disable  [--bridge-dir DIR] [--program-data DIR] [--appdata DIR]

            status is read-only and needs no administrator rights. enable and disable request
            elevation only while being called. Existing registry values are backed up before the
            first change, both registry views are verified after every change and fully rolled
            back on error. Foreign or later-modified values are never overwritten.
            """);
    }

    private sealed class Options
    {
        private readonly Dictionary<string, string> _values;

        public Options(Dictionary<string, string> values) => _values = values;

        public string? Get(string key) => _values.TryGetValue(key, out var value) ? value : null;
        public bool Has(string key) => _values.ContainsKey(key);
    }
}
