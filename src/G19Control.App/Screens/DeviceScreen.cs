using System.Windows.Media;
using G19Control.App.Localization;
using G19Control.App.Rendering;

namespace G19Control.App.Screens;

/// <summary>Connection state of the two device paths and the last G-/M-key event.</summary>
internal sealed class DeviceScreen : ILcdScreen
{
    public string Title => UiLanguage.T("Gerät");

    public void Render(DrawingContext dc, DateTimeOffset now, LcdScreenData data)
    {
        LcdDraw.Text(dc, UiLanguage.T("GERÄT"), 24, 18, 13, LcdDraw.Muted, LcdDraw.Bold);
        LcdDraw.TextRight(dc, $"{data.PageIndex}/{data.PageCount}", 300, 18, 12, LcdDraw.Dim);

        LcdDraw.Text(dc, "LCD", 24, 52, 13, LcdDraw.Muted);
        LcdDraw.Text(dc, data.LcdConnected ? data.LcdSummary : UiLanguage.T("nicht verfügbar"), 64, 50, 13, LcdDraw.Foreground);

        LcdDraw.Text(dc, "HID", 24, 80, 13, LcdDraw.Muted);
        LcdDraw.Text(dc, data.LightingSummary, 64, 78, 13, LcdDraw.Foreground);

        LcdDraw.Text(dc, UiLanguage.T("Farbe"), 24, 108, 13, LcdDraw.Muted);
        LcdDraw.Text(dc, $"#{data.BacklightHex}", 120, 106, 14, LcdDraw.Foreground);

        LcdDraw.Text(dc, UiLanguage.T("Profil"), 24, 134, 13, LcdDraw.Muted);
        LcdDraw.Text(dc, data.ProfileText, 120, 132, 14, LcdDraw.Foreground);

        LcdDraw.Text(dc, UiLanguage.T("Letzte Taste"), 24, 162, 13, LcdDraw.Muted);
        LcdDraw.Text(dc, data.LastKeyText, 124, 160, 13, LcdDraw.Foreground);

        LcdDraw.Divider(dc, 190);

        LcdDraw.Text(dc, "G19 Control · 320 × 240 · RGB565", 24, 200, 12, LcdDraw.Dim);
        LcdDraw.Text(dc, UiLanguage.T("stillstehende Karte (Frame-Skip aktiv)"), 24, 218, 12, LcdDraw.Dim);
    }
}
