using System.Globalization;
using System.Windows.Media;
using G19Control.App.Localization;
using G19Control.App.Rendering;

namespace G19Control.App.Screens;

/// <summary>Large clock with date, M-state and backlight colour.</summary>
internal sealed class ClockScreen : ILcdScreen
{
    public string Title => UiLanguage.T("Uhr");

    public void Render(DrawingContext dc, DateTimeOffset now, LcdScreenData data)
    {
        var culture = CultureInfo.CurrentUICulture;

        LcdDraw.Text(dc, now.ToString("HH:mm", culture), 24, 26, 100, LcdDraw.Foreground, LcdDraw.Bold);
        LcdDraw.Text(dc, now.ToString("ss", culture), 258, 62, 44, LcdDraw.Muted, LcdDraw.Bold);
        LcdDraw.Text(dc, now.ToString("dddd, d. MMMM yyyy", culture), 28, 146, 18, LcdDraw.Muted);

        LcdDraw.Divider(dc, 180);

        LcdDraw.Text(dc, UiLanguage.T("Profil") + ": " + data.ProfileText, 28, 192, 15, LcdDraw.Foreground);
        LcdDraw.Text(dc, $"Backlight #{data.BacklightHex}", 164, 192, 15, LcdDraw.Muted);

        var memory = data.System.TotalMemory == 0
            ? string.Empty
            : $"CPU {data.System.CpuPercent:0}%  ·  RAM {data.System.UsedMemoryPercent:0}%";

        LcdDraw.Text(dc, memory, 28, 214, 12, LcdDraw.Dim);
        LcdDraw.TextRight(dc, $"{data.PageIndex}/{data.PageCount}", 300, 214, 12, LcdDraw.Dim);
    }
}
