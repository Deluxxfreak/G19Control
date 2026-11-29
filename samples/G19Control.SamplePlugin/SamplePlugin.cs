using G19Control.LcdSdk;

namespace G19Control.SamplePlugin;

/// <summary>
/// Minimal example for the plugin API: builds the DLL into a plugin folder below
/// <c>%APPDATA%\G19Control\plugins</c> together with a <c>plugin.json</c> that names the assembly.
/// After a restart or "Plugins neu laden" the page appears as "Beispiel".
/// </summary>
public sealed class SamplePlugin : ILcdPlugin
{
    public string Title => "Beispiel";

    public void Render(ILcdCanvas canvas, LcdRenderContext context)
    {
        canvas.Clear("#101018");
        canvas.FillRect(0, 0, canvas.Width, 4, "#7E0015");

        canvas.Text("G19 Plugin-API", 20, 18, 20, "#9FD8F5", bold: true);
        canvas.Text(context.Now.ToString("HH:mm:ss"), 20, 54, 46, "#3DDC84", bold: true);
        canvas.Text(context.Now.ToString("dddd, dd.MM.yyyy"), 20, 108, 14, "#93A0A8");

        canvas.Text("CPU", 20, 142, 12, "#93A0A8");
        canvas.TextRight($"{context.CpuPercent:0} %", 300, 142, 12, "#F2F2F4");
        canvas.Bar(20, 158, 280, 10, context.CpuPercent, "#3DDC84");

        canvas.Text("RAM", 20, 178, 12, "#93A0A8");
        canvas.TextRight($"{context.RamPercent:0} %", 300, 178, 12, "#F2F2F4");
        canvas.Bar(20, 194, 280, 10, context.RamPercent, "#F5C242");

        canvas.Text(context.ProfileText, 20, 216, 11, "#6E6E78");
    }
}
