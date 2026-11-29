using System.Diagnostics;

namespace G19Control.Core.Lcd;

/// <summary>Everything a <see cref="LcdCondition"/> expression may look at.</summary>
public sealed record LcdConditionData(
    string ProfileText,
    string ProfileName,
    int PageIndex,
    int PageCount,
    bool LcdConnected,
    Func<string, bool>? IsProcessRunning = null,
    Func<DateTimeOffset>? Clock = null);

/// <summary>
/// Tiny condition language for layer visibility, so a layout can switch its own background
/// without a plugin. Expressions are combined with <c>&amp;&amp;</c>; a leading <c>!</c> negates a
/// single term.
/// </summary>
/// <remarks>
/// Supported terms: <c>always</c>, <c>lcd</c>, <c>profile:TEXT</c>, <c>page:N</c>,
/// <c>time:HH:mm-HH:mm</c> (may cross midnight) and <c>process:name</c> (with or without .exe).
/// Unknown terms are treated as false so a typo hides a layer instead of crashing a page.
/// </remarks>
public static class LcdCondition
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, (bool Running, long CheckedAt)> ProcessCache =
        new(StringComparer.OrdinalIgnoreCase);

    public static bool IsSatisfied(string? expression, LcdConditionData data)
    {
        if (string.IsNullOrWhiteSpace(expression))
            return true;

        foreach (var raw in expression.Split("&&", StringSplitOptions.RemoveEmptyEntries))
        {
            if (!EvaluateTerm(raw.Trim(), data))
                return false;
        }

        return true;
    }

    private static bool EvaluateTerm(string term, LcdConditionData data)
    {
        if (term.Length == 0)
            return true;

        var negate = term.StartsWith('!');
        if (negate)
            term = term[1..].Trim();

        var separator = term.IndexOf(':');
        var head = (separator < 0 ? term : term[..separator]).Trim().ToLowerInvariant();
        var argument = separator < 0 ? "" : term[(separator + 1)..].Trim();

        var result = head switch
        {
            "" or "always" or "true" => true,
            "lcd" or "connected" => data.LcdConnected,
            "profile" => data.ProfileText.Contains(argument, StringComparison.CurrentCultureIgnoreCase)
                || data.ProfileName.Contains(argument, StringComparison.CurrentCultureIgnoreCase),
            "page" => int.TryParse(argument, out var page) && page == data.PageIndex,
            "time" => InTimeWindow(argument, (data.Clock ?? (() => DateTimeOffset.Now))()),
            "process" => IsRunning(argument, data),
            _ => false,
        };

        return negate ? !result : result;
    }

    private static bool InTimeWindow(string argument, DateTimeOffset now)
    {
        var parts = argument.Split('-', 2, StringSplitOptions.TrimEntries);

        if (parts.Length != 2
            || !TimeSpan.TryParse(parts[0], out var from)
            || !TimeSpan.TryParse(parts[1], out var to))
            return false;

        var time = now.TimeOfDay;

        return from <= to
            ? time >= from && time < to
            : time >= from || time < to;
    }

    private static bool IsRunning(string name, LcdConditionData data)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        var process = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? name[..^4]
            : name;

        if (data.IsProcessRunning is not null)
            return data.IsProcessRunning(process);

        lock (Gate)
        {
            var now = Environment.TickCount64;

            if (ProcessCache.TryGetValue(process, out var cached) && now - cached.CheckedAt < 2000)
                return cached.Running;

            var running = false;

            try
            {
                running = Process.GetProcessesByName(process).Length > 0;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // A process that cannot be enumerated is simply "not running".
            }

            ProcessCache[process] = (running, now);
            return running;
        }
    }
}
