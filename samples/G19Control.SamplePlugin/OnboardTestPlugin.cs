using G19Control.LcdSdk;
using G19Control.Localization;

namespace G19Control.SamplePlugin;

/// <summary>
/// Live view of the onboard-memory pattern test. The host publishes a read-only snapshot in
/// <see cref="LcdRenderContext.OnboardTest"/>; this plugin never touches a HID handle itself.
/// </summary>
[PluginDebugOnly]
public sealed class OnboardTestPlugin : ILcdPlugin
{
    public string Title => Translator.T("Speichertest (Plugin)");

    public void Render(ILcdCanvas canvas, LcdRenderContext context)
    {
        canvas.Clear("#0E0E12");
        canvas.FillRect(0, 0, canvas.Width, 4, "#7E0015");

        canvas.Text(Translator.T("Onboard-Muster-Test"), 16, 12, 18, "#F2F2F4", bold: true);
        canvas.FillRect(20, 38, 280, 1, "#4A4A54");

        var state = context.OnboardTest;
        if (state is null || !state.Available)
        {
            canvas.Text(Translator.T("HID-Kanal nicht verfügbar"), 16, 70, 16, "#E84A5A", bold: true);
            canvas.Text(Translator.T("MI_01/COL02 muss HidUsb sein."), 16, 96, 12, "#93939C");
            return;
        }

        canvas.Text(Translator.TFormat($"Seite {state.Page} · Sektor {state.Sector}"), 16, 44, 11, "#93939C");
        canvas.TextRight($"#{state.Heartbeat}", 304, 44, 11, "#4A4A54");

        var overall = state.Finished
            ? state.Passed ? "PASS" : "FAIL"
            : state.Running ? state.Phase : Translator.T("BEREIT");
        var overallColor = !state.Finished ? "#F5C242" : state.Passed ? "#3DDC84" : "#E84A5A";
        canvas.TextRight(overall, 304, 12, 16, overallColor, bold: true);

        for (var i = 0; i < state.Rows.Count; i++)
        {
            var row = state.Rows[i];
            var y = 62 + i * 25;
            var color = row.Failed ? "#E84A5A"
                : row.Passed ? "#3DDC84"
                : row.Phase == Translator.T("Warten") ? "#4A4A54" : "#F5C242";

            canvas.Text(row.Name, 16, y, 13, "#F2F2F4", bold: true);
            canvas.Text(row.Phase, 68, y, 11, color);
            canvas.Text(row.Actual, 128, y, 10, "#93939C");

            if (row.Passed || row.Failed)
                canvas.TextRight(row.Failed ? "FAIL" : "PASS", 304, y, 12, color, bold: true);

            if (row.Detail.Length > 0 && (row.Passed || row.Failed))
                canvas.Text(Trim(row.Detail, 44), 16, y + 14, 9, "#4A4A54");
        }

        canvas.FillRect(20, 218, 280, 1, "#4A4A54");
        canvas.Text(Trim(state.Error, 48), 16, 224, 10,
            state.Error.Length > 0 ? "#E84A5A" : "#4A4A54");
    }

    private static string Trim(string value, int max) =>
        value.Length <= max ? value : value[..max] + "…";
}
