using System.Diagnostics;
using G19Control.Localization;
using Microsoft.Win32;

namespace G19Control.Installer;

internal sealed record Binding(
    string Interface,
    string InstanceId,
    string Service,
    string DriverId,
    string Provider,
    string InfPath);

internal sealed class DriverSnapshot
{
    public string CapturedAt { get; set; } = "";
    public List<Binding> Bindings { get; set; } = [];
}

/// <summary>
/// Handles only USB\VID_046D&PID_C229. MI_00 may be rebound to libusbK; MI_01 is observed but
/// never changed. The previous binding is captured before any pnputil call.
/// </summary>
internal static class DriverManager
{
    private const string DeviceRoot = @"SYSTEM\CurrentControlSet\Enum\USB\VID_046D&PID_C229";
    private const string ClassRoot = @"SYSTEM\CurrentControlSet\Control\Class";

    public static IReadOnlyList<Binding> Enumerate()
    {
        var result = new List<Binding>();
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(DeviceRoot);
            if (key is null)
                return result;

            foreach (var interfaceName in key.GetSubKeyNames())
            {
                if (interfaceName is not ("MI_00" or "MI_01"))
                    continue;

                using var interfaceKey = key.OpenSubKey(interfaceName);
                if (interfaceKey is null)
                    continue;

                foreach (var instance in interfaceKey.GetSubKeyNames())
                {
                    using var instanceKey = interfaceKey.OpenSubKey(instance);
                    if (instanceKey is null)
                        continue;

                    var driverId = instanceKey.GetValue("Driver")?.ToString() ?? "";
                    var service = instanceKey.GetValue("Service")?.ToString() ?? "";
                    if (driverId.Length == 0)
                        continue;

                    var (provider, infPath) = ResolveDriver(driverId);
                    result.Add(new Binding(interfaceName, instance, service, driverId, provider, infPath));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or PlatformNotSupportedException)
        {
            Console.Error.WriteLine(Translator.T("Treiberstatus nicht lesbar: ") + ex.Message);
        }

        return result.OrderBy(b => b.Interface, StringComparer.OrdinalIgnoreCase)
            .ThenBy(b => b.InstanceId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static (string Provider, string InfPath) ResolveDriver(string driverId)
    {
        var parts = driverId.Split('\\');
        if (parts.Length != 2)
            return ("", "");

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"{ClassRoot}\{parts[0]}\{parts[1]}");
            return (key?.GetValue("Provider")?.ToString() ?? "",
                key?.GetValue("InfPath")?.ToString() ?? "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or PlatformNotSupportedException)
        {
            return ("", "");
        }
    }

    public static DriverSnapshot Capture(PathLayout layout)
    {
        var snapshot = new DriverSnapshot
        {
            CapturedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            Bindings = Enumerate().ToList(),
        };
        Fs.WriteJson(System.IO.Path.Combine(layout.DriverBackup, "driver-state.json"), snapshot);
        return snapshot;
    }

    public static void PrintStatus(Reporter reporter)
    {
        var bindings = Enumerate();
        if (bindings.Count == 0)
        {
            reporter.Info(Translator.T("Kein G19-USB-Interface (VID_046D&PID_C229) gefunden."));
            return;
        }

        foreach (var binding in bindings)
            reporter.Info($"{binding.Interface} · {binding.InstanceId} · Service={binding.Service}"
                + $" · Provider={binding.Provider} · INF={binding.InfPath}");
    }

    /// <summary>
    /// Installs or replaces libusbK on MI_00. The silent pnputil path stays first; if it cannot
    /// prove success, the bundled Zadig GUI is offered as a fallback. Returns false unless the
    /// resulting binding was verified and MI_01 was proven unchanged.
    /// </summary>
    public static bool Install(
        PathLayout layout, string? infPath, Reporter reporter, bool dryRun, Options options)
    {
        var before = Capture(layout);
        PrintStatus(reporter);
        var mi01Before = before.Bindings.Where(b => b.Interface == "MI_01")
            .Select(Key).ToHashSet();

        var needsChange = before.Bindings.Any(NeedsLibusbK);
        if (!needsChange && before.Bindings.Any(b => b.Interface == "MI_00" && b.Service == "libusbK"))
        {
            reporter.Info(Translator.T("MI_00 ist bereits an libusbK gebunden; keine Treiberänderung nötig."));
            return true;
        }
        if (!needsChange)
        {
            reporter.Warn(Translator.T("Keine ersetzbare MI_00-Bindung gefunden; Treiber bleibt unverändert."));
            return true;
        }

        var forceZadig = options.Has("zadig") || options.Get("driver-mode") == "zadig";
        var noZadig = options.Has("no-zadig");
        var failure = "";

        if (!forceZadig)
            failure = TrySilentInstall(layout, infPath, reporter, dryRun);
        else if (noZadig)
        {
            var conflict = Translator.T("--zadig und --no-zadig schließen sich gegenseitig aus.");
            reporter.Error(conflict);
            return false;
        }

        if (!forceZadig && failure.Length == 0 && !dryRun)
        {
            if (!Verify(mi01Before, reporter, "pnputil"))
                return false;
            return true;
        }

        if (dryRun)
        {
            reporter.Info(failure.Length == 0
                ? Translator.T("Trockenlauf: Treiberpfad geprüft; keine Änderung ausgeführt.")
                : "Trockenlauf: " + failure + Translator.T(" Zadig-Fallback würde bereitgestellt."));
            return true;
        }

        if (noZadig)
        {
            reporter.Error(failure.Length == 0
                ? Translator.T("Zadig-Fallback ist mit --no-zadig deaktiviert.")
                : failure + Translator.T(" Zadig-Fallback ist mit --no-zadig deaktiviert."));
            return false;
        }

        reporter.Warn(failure.Length == 0
            ? Translator.T("Zadig-Pfad wurde explizit angefordert.")
            : Translator.T("Stiller Treiberpfad nicht erfolgreich: ") + failure);
        reporter.Info(Translator.T("Mitgeliefertes Zadig wird als Fallback vorbereitet."));
        var deployment = ZadigManager.Deploy(layout, options, reporter);
        if (deployment is null || !ZadigManager.Run(deployment, options, reporter))
            return false;

        return Verify(mi01Before, reporter, "Zadig");
    }

    private static string TrySilentInstall(
        PathLayout layout, string? infPath, Reporter reporter, bool dryRun)
    {
        if (string.IsNullOrWhiteSpace(infPath) || !File.Exists(infPath))
            return Translator.T("libusbK-Treiberpaket fehlt. expected: payload/Drivers/libusbK/*.inf");

        var inf = Path.GetFullPath(infPath);
        var content = File.ReadAllText(inf);
        if (!content.Contains("VID_046D&PID_C229&MI_00", StringComparison.OrdinalIgnoreCase))
            return Translator.T("INF enthält keine Hardware-ID für VID_046D&PID_C229&MI_00.");
        if (content.Contains("&MI_01", StringComparison.OrdinalIgnoreCase))
            return Translator.T("INF enthält MI_01. Installation abgebrochen, um das HID-Interface zu schützen.");
        if (!content.Contains("libusbK", StringComparison.OrdinalIgnoreCase))
            return Translator.T("INF meldet nicht libusbK als Anbieter.");

        if (dryRun)
        {
            reporter.Info("Trockenlauf: pnputil /add-driver \"" + inf + Translator.T("\" /install würde ausgeführt."));
            return "";
        }

        var backupInf = System.IO.Path.Combine(layout.DriverBackup, "Inf");
        Directory.CreateDirectory(backupInf);
        File.Copy(inf, System.IO.Path.Combine(backupInf, System.IO.Path.GetFileName(inf)), true);
        foreach (var companion in new[] { ".cat", ".sys" })
        {
            var source = System.IO.Path.ChangeExtension(inf, companion);
            if (File.Exists(source))
                File.Copy(source, System.IO.Path.Combine(backupInf, System.IO.Path.GetFileName(source)), true);
        }

        var (code, output) = RunPnp("/add-driver", inf, "/install");
        reporter.Info("pnputil Exit=" + code + ": " + output.Trim().Replace("\r\n", " | "));
        return code == 0 ? "" : Translator.T("pnputil meldete Exit=") + code + ".";
    }

    private static bool Verify(HashSet<string> mi01Before, Reporter reporter, string method)
    {
        var after = Enumerate();
        var mi01After = after.Where(b => b.Interface == "MI_01").Select(Key).ToHashSet();
        if (!mi01Before.SetEquals(mi01After))
        {
            reporter.Error(Translator.T("MI_01 wurde verändert – Installation als fehlgeschlagen gemeldet."));
            return false;
        }
        if (!after.Any(b => b.Interface == "MI_00" && b.Service == "libusbK"))
        {
            reporter.Error(Translator.TFormat($"Verifikation nach {method} fehlgeschlagen: MI_00 verwendet weiterhin nicht libusbK."));
            return false;
        }

        reporter.Info(Translator.TFormat($"Treiber verifiziert nach {method}: MI_00 = libusbK, MI_01 unverändert."));
        return true;
    }

    public static bool Restore(PathLayout layout, Reporter reporter)
    {
        var statePath = System.IO.Path.Combine(layout.DriverBackup, "driver-state.json");
        var snapshot = Fs.ReadJson<DriverSnapshot>(statePath);
        if (snapshot is null)
        {
            reporter.Error(Translator.T("Kein gespeicherter Treiberzustand: ") + statePath);
            return false;
        }

        var folder = System.IO.Path.Combine(layout.DriverBackup, "Inf");
        var restored = 0;
        foreach (var binding in snapshot.Bindings.Where(b => b.Interface == "MI_00" && NeedsLibusbK(b)))
        {
            var candidate = System.IO.Path.Combine(folder, binding.InfPath);
            if (!File.Exists(candidate))
            {
                reporter.Warn(Translator.TFormat($"Vorheriger INF {binding.InfPath} nicht gesichert – manuelle Wiederherstellung nötig."));
                continue;
            }

            var (code, output) = RunPnp("/add-driver", candidate, "/install");
            reporter.Info($"Restore {binding.InfPath}: Exit={code} {output.Trim().Replace("\r\n", " | ")}");
            if (code == 0)
                restored++;
        }

        PrintStatus(reporter);
        reporter.Info(Translator.T("MI_01 wurde während der Wiederherstellung nicht verändert."));
        return restored > 0 || !snapshot.Bindings.Any(NeedsLibusbK);
    }

    /// <summary>Only known fallback bindings are replaced; libusbK and unknown services stay untouched.</summary>
    private static bool NeedsLibusbK(Binding binding) =>
        binding.Interface == "MI_00" && binding.Service is "LGPBTDD" or "WinUSB";

    private static string Key(Binding binding) =>
        $"{binding.InstanceId}|{binding.Service}|{binding.DriverId}|{binding.Provider}|{binding.InfPath}";

    private static (int Code, string Output) RunPnp(params string[] arguments)
    {
        var start = new ProcessStartInfo("pnputil.exe")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(start);
            if (process is null)
                return (-1, Translator.T("pnputil konnte nicht gestartet werden."));

            var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit();
            return (process.ExitCode, output);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or System.ComponentModel.Win32Exception)
        {
            return (-1, ex.Message);
        }
    }
}
