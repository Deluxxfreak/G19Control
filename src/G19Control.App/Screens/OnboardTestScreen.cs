using System.Windows;
using System.Windows.Media;
using G19Control.App.Localization;
using G19Control.App.Rendering;
using G19Control.LcdSdk;

namespace G19Control.App.Screens;

/// <summary>
/// Built-in fallback page for the onboard pattern test. The same data is available to plugins
/// through <see cref="LcdRenderContext.OnboardTest"/>.
/// </summary>
internal sealed class OnboardTestScreen : ILcdScreen
{
    public string Title => UiLanguage.T("Speichertest");

    public void Render(DrawingContext dc, DateTimeOffset now, LcdScreenData data)
    {
        dc.DrawRectangle(LcdDraw.Background, null, new Rect(0, 0, LcdDraw.Width, LcdDraw.Height));
        dc.DrawRectangle(LcdDraw.Accent, null, new Rect(0, 0, LcdDraw.Width, 4));

        LcdDraw.Text(dc, UiLanguage.T("Onboard-Muster-Test"), 16, 12, 18, LcdDraw.Foreground, LcdDraw.Bold);
        LcdDraw.Divider(dc, 38);

        var state = data.OnboardTest;
        if (state is null || !state.Available)
        {
            LcdDraw.Text(dc, UiLanguage.T("HID-Kanal nicht verfügbar"), 16, 62, 16, LcdDraw.Alert, LcdDraw.Bold);
            LcdDraw.Text(dc, UiLanguage.T("MI_01/COL02 muss HidUsb sein."), 16, 88, 12, LcdDraw.Muted);
            return;
        }

        LcdDraw.Text(dc, UiLanguage.T("Karte") + $" {state.Page} · " + UiLanguage.T("Sektor") + $" {state.Sector}", 16, 46, 11, LcdDraw.Muted);
        LcdDraw.TextRight(dc, $"#{state.Heartbeat}", 304, 46, 11, LcdDraw.Dim);

        var overall = state.Finished
            ? state.Passed ? "PASS" : "FAIL"
            : state.Running ? state.Phase : UiLanguage.T("BEREIT");
        var overallBrush = !state.Finished ? LcdDraw.Warn : state.Passed ? LcdDraw.Good : LcdDraw.Alert;
        LcdDraw.TextRight(dc, overall, 304, 12, 16, overallBrush, LcdDraw.Bold);

        var rows = state.Rows;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var y = 62 + i * 25;
            var brush = row.Failed ? LcdDraw.Alert
                : row.Passed ? LcdDraw.Good
                : row.Phase == UiLanguage.T("Warten") ? LcdDraw.Dim : LcdDraw.Warn;

            LcdDraw.Text(dc, row.Name, 16, y, 13, LcdDraw.Foreground, LcdDraw.Bold);
            LcdDraw.Text(dc, row.Phase, 68, y, 11, brush);
            LcdDraw.Text(dc, row.Actual, 128, y, 10, LcdDraw.Muted);

            if (row.Failed || row.Passed)
                LcdDraw.TextRight(dc, row.Failed ? "FAIL" : "PASS", 304, y, 12, brush, LcdDraw.Bold);

            if (row.Detail.Length > 0 && (row.Failed || row.Passed))
                LcdDraw.Text(dc, Trim(row.Detail, 46), 16, y + 14, 9, LcdDraw.Dim);
        }

        LcdDraw.Divider(dc, 218);
        LcdDraw.Text(dc, Trim(state.Error, 48), 16, 224, 10,
            state.Error.Length > 0 ? LcdDraw.Alert : LcdDraw.Dim);
    }

    private static string Trim(string value, int max) =>
        value.Length <= max ? value : value[..max] + "…";
}
