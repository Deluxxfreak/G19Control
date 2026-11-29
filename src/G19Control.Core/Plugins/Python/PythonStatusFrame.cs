using G19Control.Localization;
using G19Control.Core.Lcd;

namespace G19Control.Core.Plugins.Python;

/// <summary>Builds a readable BGRA status page while a Python script has not published a frame.</summary>
public static class PythonStatusFrame
{
    public static byte[] Create(string title, string? error, string? status)
    {
        var frame = new LcdFrame();
        frame.Clear(Rgb565.Black);
        LcdTextRenderer.DrawText(frame, title, 12, 18, 2, Rgb565.White);

        var y = 62;
        if (!string.IsNullOrWhiteSpace(error))
        {
            LcdTextRenderer.DrawText(frame, Translator.T("Python-Fehler"), 12, y, 1, Rgb565.Red);
            y += 16;
            y = DrawWrapped(frame, error, 12, y, 48, Rgb565.Red);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            LcdTextRenderer.DrawText(frame, status, 12, y + 8, 1, Rgb565.Green);
        }
        else if (string.IsNullOrWhiteSpace(error))
        {
            LcdTextRenderer.DrawText(frame, Translator.T("Warte auf Frame ..."), 12, y + 8, 1, Rgb565.Cyan);
        }

        var bgra = new byte[PythonFrameProtocol.FrameByteCount];
        frame.CopyToBgra32(bgra, LcdFrame.Width * 4);
        return bgra;
    }

    private static int DrawWrapped(LcdFrame frame, string text, int x, int y, int width, ushort color)
    {
        var line = 0;
        foreach (var chunk in Split(text, width))
        {
            LcdTextRenderer.DrawText(frame, chunk, x, y + line * 14, 1, color);
            line++;
            if (line >= 8)
                break;
        }

        return y + line * 14;
    }

    private static IEnumerable<string> Split(string text, int width)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            yield return "";
            yield break;
        }

        var current = words[0];
        for (var i = 1; i < words.Length; i++)
        {
            if (current.Length + 1 + words[i].Length <= width)
                current += " " + words[i];
            else
            {
                yield return current;
                current = words[i];
            }
        }

        yield return current;
    }
}
