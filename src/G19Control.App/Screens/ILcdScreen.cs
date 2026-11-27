using System.Windows.Media;
using G19Control.Core.Lcd;
using G19Control.Core.Monitoring;
using G19Control.LcdSdk;

namespace G19Control.App.Screens;

/// <summary>Everything a screen may show, sampled once per refresh tick.</summary>
internal sealed record LcdScreenData(
    string ProfileText,
    string BacklightHex,
    bool LcdConnected,
    string LcdSummary,
    string LightingSummary,
    string LastKeyText,
    SystemSnapshot System,
    LcdDisplayStats Display,
    double MeasuredFps,
    int PageIndex,
    int PageCount,
    OnboardTestSnapshot? OnboardTest = null,
    string ProfileName = "");

/// <summary>One switchable LCD page.</summary>
internal interface ILcdScreen
{
    string Title { get; }

    /// <summary>
    /// True when the page wants global layers to keep their background intact. Plugin pages can
    /// opt out themselves through <see cref="ILcdSuppressBackgroundRemoval"/>; all other pages keep
    /// the default.
    /// </summary>
    bool SuppressBackgroundRemoval => false;

    void Render(DrawingContext dc, DateTimeOffset now, LcdScreenData data);
}
