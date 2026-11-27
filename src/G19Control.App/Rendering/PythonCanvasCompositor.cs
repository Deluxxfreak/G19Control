using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using G19Control.Core.Lcd;
using G19Control.Core.Plugins.Python;

namespace G19Control.App.Rendering;

/// <summary>
/// Replays queued ILcdCanvas calls from a Python page onto the BGRA frame the child published.
/// The Python helper only queues commands; WPF does the real drawing on the render thread, so text,
/// gradients, images and colours are identical to a C# plugin using <see cref="WpfLcdCanvas"/>.
/// </summary>
internal sealed class PythonCanvasCompositor
{
    private const int Stride = LcdFrame.Width * 4;

    private readonly string? _assetsDirectory;
    private readonly DrawingVisual _visual = new();
    private readonly RenderTargetBitmap _bitmap = new(
        LcdFrame.Width, LcdFrame.Height, 96, 96, PixelFormats.Pbgra32);
    private readonly byte[] _pixels = new byte[Stride * LcdFrame.Height];

    public PythonCanvasCompositor(string? assetsDirectory) => _assetsDirectory = assetsDirectory;

    public void Compose(Span<byte> bgra32, IReadOnlyList<PythonCanvasCommand> commands)
    {
        if (commands.Count == 0)
            return;

        var source = BitmapSource.Create(
            LcdFrame.Width, LcdFrame.Height, 96, 96,
            PixelFormats.Bgra32, null, bgra32.ToArray(), Stride);

        using (var dc = _visual.RenderOpen())
        {
            dc.DrawImage(source, new Rect(0, 0, LcdFrame.Width, LcdFrame.Height));
            var canvas = new WpfLcdCanvas(dc);
            foreach (var command in commands)
                Apply(canvas, command);
        }

        _bitmap.Render(_visual);
        _bitmap.CopyPixels(_pixels, Stride, 0);
        _pixels.CopyTo(bgra32);
    }

    private void Apply(WpfLcdCanvas canvas, PythonCanvasCommand command)
    {
        var args = command.Args;
        switch (command.Op.ToLowerInvariant())
        {
            case "clear":
                canvas.Clear(Text(args, "color", "#000000"));
                break;

            case "fill_rect":
                canvas.FillRect(
                    Number(args, "x"), Number(args, "y"),
                    Number(args, "width"), Number(args, "height"),
                    Text(args, "color", "#FFFFFF"));
                break;

            case "stroke_rect":
                canvas.StrokeRect(
                    Number(args, "x"), Number(args, "y"),
                    Number(args, "width"), Number(args, "height"),
                    Number(args, "thickness", 1), Text(args, "color", "#FFFFFF"));
                break;

            case "line":
                canvas.Line(
                    Number(args, "x1"), Number(args, "y1"),
                    Number(args, "x2"), Number(args, "y2"),
                    Number(args, "thickness", 1), Text(args, "color", "#FFFFFF"));
                break;

            case "text":
                canvas.Text(
                    Text(args, "text", ""), Number(args, "x"), Number(args, "y"),
                    Number(args, "size", 10), Text(args, "color", "#FFFFFF"), Bool(args, "bold"));
                break;

            case "text_right":
                canvas.TextRight(
                    Text(args, "text", ""), Number(args, "right"), Number(args, "y"),
                    Number(args, "size", 10), Text(args, "color", "#FFFFFF"), Bool(args, "bold"));
                break;

            case "bar":
                canvas.Bar(
                    Number(args, "x"), Number(args, "y"),
                    Number(args, "width"), Number(args, "height"),
                    Number(args, "percent"), Text(args, "color", "#FFFFFF"));
                break;

            case "gradient_bar":
                canvas.GradientBar(
                    Number(args, "x"), Number(args, "y"),
                    Number(args, "width"), Number(args, "height"), Number(args, "percent"),
                    Text(args, "fromHex", "#FFFFFF"), Text(args, "toHex", "#FFFFFF"));
                break;

            case "gradient_rect":
                canvas.GradientRect(
                    Number(args, "x"), Number(args, "y"),
                    Number(args, "width"), Number(args, "height"),
                    Text(args, "fromHex", "#FFFFFF"), Text(args, "toHex", "#FFFFFF"));
                break;

            case "image":
                canvas.Image(
                    Resolve(Text(args, "path", "")),
                    Number(args, "x"), Number(args, "y"),
                    Number(args, "width"), Number(args, "height"));
                break;

            case "video":
                // Python video is a persistent clip managed by PythonVideoCompositor, not a
                // per-frame canvas command. The helper's Video() alias routes there directly.
                break;
        }
    }

    private string Resolve(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path)
            || string.IsNullOrWhiteSpace(_assetsDirectory))
            return path;

        return Path.GetFullPath(Path.Combine(_assetsDirectory, path));
    }

    private static double Number(JsonElement args, string name, double fallback = 0) =>
        args.TryGetProperty(name, out var node) && node.ValueKind == JsonValueKind.Number
        && node.TryGetDouble(out var value) ? value : fallback;

    private static string Text(JsonElement args, string name, string fallback) =>
        args.TryGetProperty(name, out var node) && node.ValueKind == JsonValueKind.String
            ? node.GetString() ?? fallback
            : fallback;

    private static bool Bool(JsonElement args, string name) =>
        args.TryGetProperty(name, out var node) && node.ValueKind == JsonValueKind.True;
}
