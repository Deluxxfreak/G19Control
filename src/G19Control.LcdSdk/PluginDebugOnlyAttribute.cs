using System.ComponentModel;

namespace G19Control.LcdSdk;

/// <summary>
/// Internal debug marker for diagnostic plugins. A marked plugin is discovered only by a Debug
/// build of the host; Release builds ignore it. This is deliberately not part of the documented
/// plugin API and is only used by the in-repo diagnostic sample.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class PluginDebugOnlyAttribute : Attribute;
