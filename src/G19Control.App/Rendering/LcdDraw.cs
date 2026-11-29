using System.Globalization;
using System.Windows;
using System.Windows.Media;
using G19Control.Core.Keys;
using G19Control.Core.Lcd;

namespace G19Control.App.Rendering;

/// <summary>Drawing primitives for the 320x240 LCD surface.</summary>
internal static class LcdDraw
{
    public const double Width = LcdFrame.Width;
    public const double Height = LcdFrame.Height;

    public static readonly Typeface Regular = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    public static readonly Typeface Bold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public static readonly Brush Background = Freeze(new SolidColorBrush(Color.FromRgb(0x0E, 0x0E, 0x12)));
    public static readonly Brush Accent = Freeze(new SolidColorBrush(Color.FromRgb(0x7E, 0x00, 0x15)));
    public static readonly Brush Foreground = Freeze(new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF4)));
    public static readonly Brush Muted = Freeze(new SolidColorBrush(Color.FromRgb(0x93, 0x93, 0x9C)));
    public static readonly Brush Dim = Freeze(new SolidColorBrush(Color.FromRgb(0x4A, 0x4A, 0x54)));
    public static readonly Brush Track = Freeze(new SolidColorBrush(Color.FromRgb(0x26, 0x26, 0x2E)));
    public static readonly Brush Good = Freeze(new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x84)));
    public static readonly Brush Warn = Freeze(new SolidColorBrush(Color.FromRgb(0xF5, 0xC2, 0x42)));
    public static readonly Brush Alert = Freeze(new SolidColorBrush(Color.FromRgb(0xE8, 0x4A, 0x5A)));
    public static readonly Brush OverlayBackground =
        Freeze(new SolidColorBrush(Color.FromArgb(0xD8, 0x0E, 0x0E, 0x12)));

    public static void Text(DrawingContext dc, string text, double x, double y, double size, Brush brush, Typeface? typeface = null)
    {
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface ?? Regular,
            size,
            brush,
            1.0);

        dc.DrawText(formatted, new Point(x, y));
    }

    /// <summary>Draws text right-aligned so that it ends at <paramref name="right"/>.</summary>
    public static void TextRight(DrawingContext dc, string text, double right, double y, double size, Brush brush, Typeface? typeface = null)
    {
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface ?? Regular,
            size,
            brush,
            1.0);

        dc.DrawText(formatted, new Point(right - formatted.Width, y));
    }

    public static void Divider(DrawingContext dc, double y, double left = 20, double right = 300)
    {
        dc.DrawRectangle(Dim, null, new Rect(left, y, right - left, 1));
    }

    public static void Bar(DrawingContext dc, Rect rect, double percent, Brush fill)
    {
        dc.DrawRoundedRectangle(Track, null, rect, 3, 3);

        var clamped = Math.Clamp(percent, 0, 100) / 100.0;
        if (clamped <= 0)
            return;

        var width = Math.Max(2, rect.Width * clamped);
        dc.DrawRoundedRectangle(fill, null, new Rect(rect.X, rect.Y, width, rect.Height), 3, 3);
    }

    public static Brush LoadBrush(double percent) => percent switch
    {
        >= 85 => Alert,
        >= 60 => Warn,
        _ => Good,
    };

    /// <summary>
    /// Draws a vector symbol for a media action inside the given square. Vector shapes avoid
    /// depending on an installed icon font or emoji fallback on the LCD.
    /// </summary>
    public static void Icon(
        DrawingContext dc, LcdMediaFeedbackKind kind, double x, double y, double size, Brush brush)
    {
        switch (kind)
        {
            case LcdMediaFeedbackKind.Play:
                Triangle(dc, brush, x + size * 0.15, y, x + size * 0.95, y + size / 2,
                    x + size * 0.15, y + size);
                break;

            case LcdMediaFeedbackKind.Pause:
                dc.DrawRectangle(brush, null,
                    new Rect(x + size * 0.12, y + size * 0.1, size * 0.28, size * 0.8));
                dc.DrawRectangle(brush, null,
                    new Rect(x + size * 0.60, y + size * 0.1, size * 0.28, size * 0.8));
                break;

            case LcdMediaFeedbackKind.Stop:
                dc.DrawRectangle(brush, null,
                    new Rect(x + size * 0.15, y + size * 0.15, size * 0.7, size * 0.7));
                break;

            case LcdMediaFeedbackKind.Volume:
                Speaker(dc, brush, x, y, size);
                break;

            case LcdMediaFeedbackKind.SeekBackward:
            case LcdMediaFeedbackKind.SeekForward:
                var forward = kind == LcdMediaFeedbackKind.SeekForward;
                if (forward)
                {
                    Triangle(dc, brush, x + size * 0.1, y, x + size * 0.85, y + size / 2,
                        x + size * 0.1, y + size);
                    dc.DrawRectangle(brush, null,
                        new Rect(x + size * 0.88, y, size * 0.1, size));
                }
                else
                {
                    Triangle(dc, brush, x + size * 0.9, y, x + size * 0.15, y + size / 2,
                        x + size * 0.9, y + size);
                    dc.DrawRectangle(brush, null,
                        new Rect(x + size * 0.02, y, size * 0.1, size));
                }
                break;

            case LcdMediaFeedbackKind.Navigate:
                Triangle(dc, brush, x, y + size * 0.15, x + size * 0.42, y + size / 2,
                    x, y + size * 0.85);
                Triangle(dc, brush, x + size * 0.58, y + size * 0.15, x + size, y + size / 2,
                    x + size * 0.58, y + size * 0.85);
                break;

            case LcdMediaFeedbackKind.SeekModeOn:
                dc.DrawEllipse(brush, null,
                    new Point(x + size / 2, y + size / 2), size * 0.45, size * 0.45);
                dc.DrawEllipse(Background, null,
                    new Point(x + size / 2, y + size / 2), size * 0.2, size * 0.2);
                break;

            case LcdMediaFeedbackKind.SeekModeOff:
                var ring = new StreamGeometry();
                using (var context = ring.Open())
                {
                    context.BeginFigure(new Point(x + size * 0.95, y + size / 2), false, true);
                    context.ArcTo(new Point(x + size * 0.05, y + size / 2),
                        new Size(size * 0.45, size * 0.45), 0, true, SweepDirection.Clockwise,
                        true, true);
                    context.ArcTo(new Point(x + size * 0.95, y + size / 2),
                        new Size(size * 0.45, size * 0.45), 0, true, SweepDirection.Clockwise,
                        true, true);
                }
                ring.Freeze();
                dc.DrawGeometry(null, new Pen(brush, 1.6), ring);
                break;
        }
    }

    private static void Triangle(
        DrawingContext dc, Brush brush, double ax, double ay, double bx, double by,
        double cx, double cy)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(ax, ay), true, true);
            context.LineTo(new Point(bx, by), true, true);
            context.LineTo(new Point(cx, cy), true, true);
        }
        geometry.Freeze();
        dc.DrawGeometry(brush, null, geometry);
    }

    private static void Speaker(DrawingContext dc, Brush brush, double x, double y, double size)
    {
        // Keep every part between 0 and size so the symbol cannot be clipped by the neighbouring
        // key chip. The second sound wave used to reach 1.18 * size.
        Triangle(dc, brush, x, y + size * 0.38, x + size * 0.32, y + size * 0.38,
            x + size * 0.32, y + size * 0.62);
        dc.DrawRectangle(brush, null,
            new Rect(x + size * 0.32, y + size * 0.38, size * 0.18, size * 0.24));

        SoundWave(dc, brush, x + size * 0.58, y + size / 2, size * 0.16);
        SoundWave(dc, brush, x + size * 0.72, y + size / 2, size * 0.27);
    }

    /// <summary>Right-facing semicircle used as a speaker sound wave.</summary>
    private static void SoundWave(DrawingContext dc, Brush brush, double centerX, double centerY, double radius)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(centerX, centerY - radius), false, true);
            context.ArcTo(new Point(centerX, centerY + radius), new Size(radius, radius),
                0, false, SweepDirection.Clockwise, true, true);
        }
        geometry.Freeze();
        dc.DrawGeometry(null, new Pen(brush, 1.5), geometry);
    }

    private static T Freeze<T>(T brush) where T : Freezable
    {
        brush.Freeze();
        return brush;
    }
}
