using G19Control.Localization;
using System.ComponentModel;
using System.Diagnostics;

namespace G19Control.Core.Devices;

/// <summary>Result of one attempt to stop the old Logitech Gaming Software.</summary>
public readonly record struct LgsStopResult(int Stopped, IReadOnlyList<string> Failed)
{
    public bool AnyStopped => Stopped > 0;
}

/// <summary>
/// Stops the old Logitech Gaming Software (LGS) and its LCD applets. LGS keeps the G19 display
/// node open and writes to it continuously, so it has to go before this app can own the LCD.
/// </summary>
/// <remarks>
/// Only LGS is touched. G HUB uses different process names and a different driver, so a G915
/// (or any other G HUB device) keeps working. A process that runs elevated cannot be stopped
/// from a normal user session; the failure is reported instead of retried in a tight loop.
/// </remarks>
public static class LgsGuard
{
    // RestartLCore would bring LCore back; applets are the programs LGS starts for its LCD pages.
    private static readonly string[] CoreNames =
    [
        "RestartLCore",
        "LCore",
        "LGS",
        "Logitech Game Integrations",
    ];

    private static readonly string[] AppletNames =
    [
        "LCDClock",
        "LCDCountdown",
        "LCDMedia",
        "LCDMovieViewer",
        "LCDPictureViewer",
        "LCDPOP3",
        "LCDRSS",
        "LCDWebCam",
        "LCDYouTube",
    ];

    /// <summary>
    /// True while any LGS LCD applet is alive. LCore itself is ignored. Process ids served by the
    /// in-process shim are kept alive: killing them would end their shim session, not free the LCD.
    /// </summary>
    public static bool AreAppletsRunning(IReadOnlySet<int>? keepAliveProcessIds = null)
    {
        foreach (var name in AppletNames)
        {
            Process[] processes;

            try
            {
                processes = Process.GetProcessesByName(name);
            }
            catch (Exception ex) when (ex is InvalidOperationException
                or NotSupportedException or Win32Exception)
            {
                continue;
            }

            try
            {
                foreach (var process in processes)
                {
                    if (!process.HasExited && !IsKeepAliveProcess(process.Id, keepAliveProcessIds))
                        return true;
                }
            }
            finally
            {
                foreach (var process in processes)
                    process.Dispose();
            }
        }

        return false;
    }

    /// <summary>True while any known LGS process is alive, ignoring shim-managed applet PIDs.</summary>
    public static bool IsRunning(IReadOnlySet<int>? keepAliveProcessIds = null)
    {
        foreach (var name in CoreNames.Concat(AppletNames))
        {
            Process[] processes;

            try
            {
                processes = Process.GetProcessesByName(name);
            }
            catch (Exception ex) when (ex is InvalidOperationException
                or NotSupportedException or Win32Exception)
            {
                continue;
            }

            try
            {
                foreach (var process in processes)
                {
                    if (!process.HasExited && !IsKeepAliveProcess(process.Id, keepAliveProcessIds))
                        return true;
                }
            }
            finally
            {
                foreach (var process in processes)
                    process.Dispose();
            }
        }

        return false;
    }

    /// <summary>
    /// Ends only the LCD applets. LCore stays alive so the SDK button channel remains available.
    /// Shim-managed applets are skipped so a permanent bridge can be tested without interference.
    /// </summary>
    public static LgsStopResult StopApplets(
        int waitMs = 1500,
        IReadOnlySet<int>? keepAliveProcessIds = null)
    {
        var stopped = 0;
        var failed = new List<string>();

        foreach (var name in AppletNames)
            stopped += StopByName(name, failed, waitMs, keepAliveProcessIds);

        if (stopped > 0)
        {
            foreach (var name in AppletNames)
                stopped += StopByName(name, failed, waitMs, keepAliveProcessIds);
        }

        return new LgsStopResult(stopped, failed);
    }

    /// <summary>
    /// Ends LGS and its applets. RestartLCore goes first so nothing respawns LCore while the rest
    /// is stopped. The method is best effort and never throws for a single protected process.
    /// </summary>
    public static LgsStopResult Stop(
        int waitMs = 1500,
        IReadOnlySet<int>? keepAliveProcessIds = null)
    {
        var stopped = 0;
        var failed = new List<string>();

        // The order matters: the restarter first, then the main process, then its applets.
        foreach (var name in CoreNames.Concat(AppletNames))
            stopped += StopByName(name, failed, waitMs, keepAliveProcessIds);

        // LCore may have respawned an applet in the meantime; one cheap second pass settles that.
        if (stopped > 0)
        {
            foreach (var name in AppletNames)
                stopped += StopByName(name, failed, waitMs, keepAliveProcessIds);
        }

        return new LgsStopResult(stopped, failed);
    }

    /// <summary>
    /// True when the process id belongs to an applet session hosted by g19control. Such applets
    /// are shim clients and must not be killed by the legacy LGS auto-stop.
    /// </summary>
    public static bool IsKeepAliveProcess(int processId, IReadOnlySet<int>? keepAliveProcessIds) =>
        keepAliveProcessIds is not null && keepAliveProcessIds.Contains(processId);

    private static int StopByName(
        string name,
        List<string> failed,
        int waitMs,
        IReadOnlySet<int>? keepAliveProcessIds)
    {
        Process[] processes;

        try
        {
            processes = Process.GetProcessesByName(name);
        }
        catch (Exception ex) when (ex is InvalidOperationException
            or NotSupportedException or Win32Exception)
        {
            failed.Add($"{name}: {ex.Message}");
            return 0;
        }

        var stopped = 0;

        foreach (var process in processes)
        {
            try
            {
                if (process.HasExited || IsKeepAliveProcess(process.Id, keepAliveProcessIds))
                    continue;

                process.Kill();

                if (process.WaitForExit(waitMs))
                    stopped++;
                else
                    failed.Add(Translator.TFormat($"{name} reagiert nicht"));
            }
            catch (Exception ex) when (ex is InvalidOperationException
                or NotSupportedException or Win32Exception or AggregateException)
            {
                // Access denied is the normal case when LGS runs elevated.
                failed.Add($"{name}: {ex.Message}");
            }
            finally
            {
                process.Dispose();
            }
        }

        return stopped;
    }
}
