using System.Windows;
using System.Windows.Media;
using G19Control.App.Localization;
using G19Control.App.Rendering;

namespace G19Control.App.Screens;

/// <summary>CPU, memory and uptime, plus the LCD link statistics.</summary>
internal sealed class SystemScreen : ILcdScreen
{
    public string Title => "System";

    public void Render(DrawingContext dc, DateTimeOffset now, LcdScreenData data)
    {
        var cpu = data.System.CpuPercent;
        var usedPercent = data.System.UsedMemoryPercent;

        LcdDraw.Text(dc, "SYSTEM", 24, 18, 13, LcdDraw.Muted, LcdDraw.Bold);
        LcdDraw.TextRight(dc, $"{data.PageIndex}/{data.PageCount}", 300, 18, 12, LcdDraw.Dim);

        LcdDraw.Text(dc, "CPU", 24, 54, 13, LcdDraw.Muted);
        LcdDraw.TextRight(dc, $"{cpu:0} %", 296, 50, 22, LcdDraw.Foreground, LcdDraw.Bold);
        LcdDraw.Bar(dc, new Rect(24, 82, 272, 12), cpu, LcdDraw.LoadBrush(cpu));

        LcdDraw.Text(dc, UiLanguage.T("Arbeitsspeicher"), 24, 110, 13, LcdDraw.Muted);
        var memoryText = data.System.TotalMemory == 0
            ? "–"
            : $"{data.System.UsedMemory / 1024.0 / 1024 / 1024:0.0} / {data.System.TotalMemory / 1024.0 / 1024 / 1024:0.0} GB";
        LcdDraw.TextRight(dc, memoryText, 296, 108, 14, LcdDraw.Foreground);
        LcdDraw.Bar(dc, new Rect(24, 132, 272, 12), usedPercent, LcdDraw.LoadBrush(usedPercent));

        LcdDraw.Text(dc, UiLanguage.T("Laufzeit"), 24, 160, 13, LcdDraw.Muted);
        LcdDraw.TextRight(dc, FormatUptime(data.System.Uptime), 296, 158, 14, LcdDraw.Foreground);

        LcdDraw.Divider(dc, 186);

        var stats = data.Display;
        LcdDraw.Text(dc, $"Frame {stats.LastSubmitMilliseconds:0} ms  ·  {data.MeasuredFps:0.0} fps " + UiLanguage.T("effektiv"), 24, 198, 12, LcdDraw.Dim);
        LcdDraw.Text(dc, UiLanguage.T("gesendet") + $" {stats.FramesSent}  ·  " + UiLanguage.T("übersprungen") + $" {stats.FramesSkipped}", 24, 216, 12, LcdDraw.Dim);
    }

    private static string FormatUptime(TimeSpan uptime) =>
        uptime.Days > 0
            ? $"{uptime.Days} d {uptime.Hours:00}:{uptime.Minutes:00}"
            : $"{uptime.Hours:00}:{uptime.Minutes:00}:{uptime.Seconds:00}";
}
