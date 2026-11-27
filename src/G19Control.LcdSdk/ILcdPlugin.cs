namespace G19Control.LcdSdk;

/// <summary>
/// One LCD page implemented in a C# class library. Drop the DLL into
/// <c>%APPDATA%\G19Control\plugins</c>; the app loads every public, non-abstract class with a
/// parameterless constructor, shows <see cref="Title"/> as a page button and calls
/// <see cref="Render"/> on the UI thread for every frame while the page is visible.
/// </summary>
public interface ILcdPlugin
{
    /// <summary>Page name shown in the app (keep it short).</summary>
    string Title { get; }

    /// <summary>Draws one 320×240 frame. Exceptions are caught by the app and shown as status text.</summary>
    void Render(ILcdCanvas canvas, LcdRenderContext context);
}
