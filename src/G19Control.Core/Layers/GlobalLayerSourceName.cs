namespace G19Control.Core.Layers;

/// <summary>
/// Normalises editable source text before it is saved. Plugin installer entries carry the
/// synthetic alias <c>id (LayerName)</c>, plugin pages carry <c>Title (Plugin-Seite)</c>. Card and
/// applet names may legitimately contain parentheses and are never shortened.
/// </summary>
public static class GlobalLayerSourceName
{
    /// <summary>Stored suffix that marks a plugin page used as a user-owned layer source.</summary>
    public const string PluginPageSuffix = " (Plugin-Seite)";

    public static string Normalize(string text, GlobalLayerSourceKind kind)
    {
        var trimmed = text.Trim();
        if (kind != GlobalLayerSourceKind.Plugin)
            return trimmed;

        // The page suffix must survive: it distinguishes an applet-like plugin frame from a static
        // ILcdGlobalLayer with the same name and is resolved back to the page title at render time.
        if (trimmed.EndsWith(PluginPageSuffix, StringComparison.OrdinalIgnoreCase))
            return trimmed;

        var marker = trimmed.IndexOf(" (", StringComparison.Ordinal);
        return marker > 0 && trimmed.EndsWith(')') ? trimmed[..marker].TrimEnd() : trimmed;
    }

    /// <summary>Builds the editable alias for a loaded plugin page.</summary>
    public static string PluginPageAlias(string title) => title.Trim() + PluginPageSuffix;

    /// <summary>Returns the plugin page title when the source carries the page alias.</summary>
    public static bool TryGetPluginPageTitle(string source, out string title)
    {
        var trimmed = source.Trim();
        if (trimmed.EndsWith(PluginPageSuffix, StringComparison.OrdinalIgnoreCase))
        {
            title = trimmed[..^PluginPageSuffix.Length].TrimEnd();
            return title.Length > 0;
        }

        title = "";
        return false;
    }
}
