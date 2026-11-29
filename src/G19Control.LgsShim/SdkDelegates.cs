using System.Runtime.InteropServices;

namespace G19Control.LgsShim;

/// <summary>
/// Managed mirrors of the verified Logitech LCD SDK exports. C++ bool is one byte, hence
/// <see cref="UnmanagedType.I1"/>; the real SDK uses cdecl and a Unicode friendly name.
/// </summary>
[UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
[return: MarshalAs(UnmanagedType.I1)]
public delegate bool LogiLcdInitDelegate(string friendlyName, int lcdType);

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
[return: MarshalAs(UnmanagedType.I1)]
public delegate bool LogiLcdIsConnectedDelegate(int lcdType);

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
[return: MarshalAs(UnmanagedType.I1)]
public delegate bool LogiLcdIsButtonPressedDelegate(int button);

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
public delegate void LogiLcdShutdownDelegate();

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
[return: MarshalAs(UnmanagedType.I1)]
public delegate bool LogiLcdSetBackgroundDelegate(IntPtr bitmap);

[UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
[return: MarshalAs(UnmanagedType.I1)]
public delegate bool LogiLcdColorSetTitleDelegate(string text, int red, int green, int blue);

[UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
[return: MarshalAs(UnmanagedType.I1)]
public delegate bool LogiLcdColorSetTextDelegate(int line, string text, int red, int green, int blue);

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
public delegate void LogiLcdUpdateDelegate();

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
[return: MarshalAs(UnmanagedType.I1)]
public delegate bool LogiLcdSetAsForegroundAppDelegate(bool foreground);
