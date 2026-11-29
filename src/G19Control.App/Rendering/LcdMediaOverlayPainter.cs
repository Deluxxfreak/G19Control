using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using G19Control.App.Localization;
using G19Control.Core.Keys;
using G19Control.Core.Lcd;

namespace G19Control.App.Rendering;

/// <summary>
/// Shared drawing of the permanent media/status overlay. Both the widget screen and the direct
/// video playback use it so the LCD looks the same in every display mode.
/// </summary>
internal static class LcdMediaOverlayPainter
{
    /// <summary>Global bottom strip used when a layout does not define its own OSD geometry.</summary>
    public static Rect DefaultGeometry(bool twoLines = false)
    {
        // Two volume lines need the extra height; a single line stays compact. The old fixed 1/7
        // height clipped the speaker waves and let text overlap the key chip.
        var height = Math.Clamp(LcdDraw.Height / (twoLines ? 5 : 6), 42, 64);
        return new Rect(4, LcdDraw.Height - height - 4, LcdDraw.Width - 8, height);
    }

    /// <summary>Draws the overlay into the given rectangle. Callers own the target context.</summary>
    public static void Draw(DrawingContext dc, LcdMediaFeedback feedback, Rect strip)
    {
        if (strip.Width < 60 || strip.Height < 24)
            return;

        dc.DrawRoundedRectangle(LcdDraw.OverlayBackground, null, strip, 4, 4);
        dc.DrawRoundedRectangle(null, new Pen(LcdDraw.Dim, 1), strip, 4, 4);

        var pad = Math.Max(4, strip.Height / 10);
        // Leave the full symbol inside its square: the speaker waves previously extended beyond
        // the icon box and were clipped by the chip/text drawn right next to it.
        var iconSize = Math.Min(strip.Height - 2 * pad, 36);
        LcdDraw.Icon(dc, feedback.Kind, strip.X + pad, strip.Y + (strip.Height - iconSize) / 2,
            iconSize, feedback.Muted ? LcdDraw.Alert : LcdDraw.Foreground);

        var chipHeight = Math.Max(14, strip.Height / 4);
        var chipWidth = Math.Max(24, feedback.KeyLabel.Length * 8 + 12);
        var chip = new Rect(strip.X + pad + iconSize + pad, strip.Y + pad, chipWidth, chipHeight);
        dc.DrawRoundedRectangle(LcdDraw.Track, null, chip, 3, 3);
        LcdDraw.Text(dc, feedback.KeyLabel, chip.X + 6, chip.Y + 2,
            Math.Min(13, chipHeight - 3), LcdDraw.Muted);

        var textX = chip.X + chipWidth + pad;
        var textWidth = Math.Max(10, strip.X + strip.Width - textX - pad);
        var twoLines = feedback.SecondaryVolume is not null;
        var textSize = Math.Min(16, Math.Max(12, strip.Height / (twoLines ? 4 : 3)));
        var brush = feedback.Muted ? LcdDraw.Alert : LcdDraw.Foreground;
        OverlayText(dc, Describe(feedback), textX, strip.Y + pad,
            textWidth, textSize, brush);

        if (feedback.Kind == LcdMediaFeedbackKind.Volume)
        {
            var barHeight = Math.Max(7, strip.Height / 12);
            var barY = twoLines
                ? strip.Y + pad + textSize + 2
                : strip.Y + strip.Height - pad - barHeight;
            LcdDraw.Bar(dc, new Rect(textX, barY, textWidth, barHeight),
                feedback.Muted ? 0 : feedback.Volume ?? 0,
                feedback.Muted ? LcdDraw.Alert : LcdDraw.Good);

            if (twoLines)
            {
                var secondY = barY + barHeight + 3;
                OverlayText(dc, $"Win {feedback.SecondaryVolume:0} %", textX, secondY,
                    textWidth / 2, textSize, feedback.SecondaryMuted ? LcdDraw.Alert : LcdDraw.Muted);
                LcdDraw.Bar(dc, new Rect(textX + textWidth / 2 + 4, secondY + 2,
                        textWidth / 2 - 4, barHeight),
                    feedback.SecondaryMuted ? 0 : feedback.SecondaryVolume ?? 0,
                    feedback.SecondaryMuted ? LcdDraw.Alert : LcdDraw.Good);
            }
        }
    }

    private static string Describe(LcdMediaFeedback feedback) => feedback.Kind switch
    {
        LcdMediaFeedbackKind.Play => UiLanguage.T("Wiedergabe"),
        LcdMediaFeedbackKind.Pause => UiLanguage.T("Pause"),
        LcdMediaFeedbackKind.Stop => UiLanguage.T("Stopp"),
        LcdMediaFeedbackKind.Volume => feedback.Muted ? UiLanguage.T("stumm") : UiLanguage.TFormat($"Ton {feedback.Volume:0} %"),
        LcdMediaFeedbackKind.SeekBackward or LcdMediaFeedbackKind.SeekForward =>
            $"{Position(feedback.Position)} / {Position(feedback.Duration)}",
        LcdMediaFeedbackKind.Navigate => feedback.Title ?? UiLanguage.T("Anderes Video"),
        LcdMediaFeedbackKind.SeekModeOn => UiLanguage.T("Seek-Modus AN"),
        LcdMediaFeedbackKind.SeekModeOff => UiLanguage.T("Seek-Modus AUS"),
        _ => "",
    };

    private static string Position(TimeSpan? value)
    {
        if (value is null || value.Value.TotalSeconds < 0)
            return "0:00";
        return $"{(int)value.Value.TotalMinutes}:{value.Value.Seconds:00}";
    }

    private static void OverlayText(
        DrawingContext dc, string text, double x, double y, double width, double size, Brush brush)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var formatted = new FormattedText(
            text, CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight, LcdDraw.Regular, size, brush, 1.0)
        {
            MaxTextWidth = width,
            Trimming = TextTrimming.CharacterEllipsis,
        };
        dc.DrawText(formatted, new Point(x, y));
    }
}
