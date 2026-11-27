using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using G19Control.Core;
using G19Control.Core.Compatibility;
using G19Control.Core.Devices;
using G19Control.Core.Lcd;
using G19Control.LgsShim;

namespace G19Control.LgsNativeHost;

/// <summary>
/// Managed side of the native foreign-process proof. These [UnmanagedCallersOnly] entry points
/// are loaded by hostfxr from a real native DLL and expose the eight documented LogiLcd* exports.
/// The shim itself stays driver-free; only this host may open a device, and only when the caller
/// explicitly opts in with G19_SHIM_REAL=1.
/// </summary>
internal static class Program
{
    private static int Main()
    {
        Console.Error.WriteLine(
            "g19lgsnativehost is a host assembly for a native LogiLcd* bridge. " +
            "Load it through hostfxr, do not start it directly.");
        return 2;
    }
}

public static unsafe class LgsNativeExports
{
    private static readonly object Gate = new();
    private static LgsSdkShim? _shim;
    private static G19Device? _device;

    private static void EnsureShim()
    {
        if (_shim is not null)
            return;

        lock (Gate)
        {
            if (_shim is not null)
                return;

            ILgsCompatBackend backend;
            var real = Environment.GetEnvironmentVariable("G19_SHIM_REAL") == "1";
            if (real)
            {
                // Explicit host opt-in: real hardware, libusbK display node, writes enabled.
                _device = G19Device.Open(LcdTransportKind.LibusbK);
                var capabilities = _device.HasLcd ? DeviceProfiles.G19 : DeviceProfiles.Resolve(
                    DeviceIds.LogitechVendorId, DeviceIds.G19HubProductId);
                var adapter = new G19CompatBackend(
                    capabilities, _device.Lcd, _device.Lighting, allowDisplayWrites: true);
                Log($"Host: real=1 transport={_device.LcdTransport} hasLcd={_device.HasLcd} " +
                    $"hasLighting={_device.Lighting is not null} allowDisplayWrites={adapter.AllowDisplayWrites} " +
                    $"profile={capabilities.Identity.Model}");
                backend = adapter;
            }
            else
            {
                Log("Host: real=0 FakeLgsCompatBackend (no hardware writes)");
                backend = new FakeLgsCompatBackend();
            }

            var shim = new LgsSdkShim(backend);
            shim.UnsupportedCalled += call => Log($"UnsupportedCalled: {call}");
            shim.ConnectionLost += () => Log("ConnectionLost");
            shim.AppletStarted += session => Log(
                $"AppletStarted: {session.FriendlyName} type={session.LcdType} gen={session.Generation}");
            shim.AppletStopped += session => Log($"AppletStopped: gen={session.Generation}");
            _shim = shim;
            Log($"Host: {shim.DeviceInfo}");
        }
    }

    private static byte Report(string call, bool ok)
    {
        var last = _shim?.LastError ?? "";
        Log($"{call} -> {(ok ? "true" : "false")} lastErrorKind={_shim?.LastErrorKind} lastError='{last}'");
        return ok ? (byte)1 : (byte)0;
    }

    private static void Log(string message)
    {
        var line = $"{DateTimeOffset.Now:O} {message}";
        var path = Environment.GetEnvironmentVariable("G19_SHIM_LOG");
        if (string.IsNullOrWhiteSpace(path))
        {
            Console.Error.WriteLine(line);
            return;
        }

        try
        {
            File.AppendAllText(path, line + Environment.NewLine);
        }
        catch (Exception ex)
        {
            // Never swallow a logging failure silently: the native caller sees it on stderr.
            Console.Error.WriteLine($"{line} [LOG-FEHLER: {ex.Message}]");
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "LogiLcdInit", CallConvs = [typeof(CallConvCdecl)])]
    public static byte Init(char* friendlyName, int lcdType)
    {
        try
        {
            EnsureShim();
            var name = friendlyName is null ? "" : new string(friendlyName);
            return Report($"LogiLcdInit('{name}', {lcdType})", _shim!.Initialize(name, lcdType));
        }
        catch (Exception ex)
        {
            Log($"LogiLcdInit Exception: {ex}");
            return 0;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "LogiLcdIsConnected", CallConvs = [typeof(CallConvCdecl)])]
    public static byte IsConnected(int lcdType)
    {
        try
        {
            EnsureShim();
            return Report($"LogiLcdIsConnected({lcdType})", _shim!.IsConnected(lcdType));
        }
        catch (Exception ex)
        {
            Log($"LogiLcdIsConnected Exception: {ex}");
            return 0;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "LogiLcdIsButtonPressed", CallConvs = [typeof(CallConvCdecl)])]
    public static byte IsButtonPressed(int button)
    {
        try
        {
            EnsureShim();
            return Report($"LogiLcdIsButtonPressed(0x{button:X6})", _shim!.IsButtonPressed(button));
        }
        catch (Exception ex)
        {
            Log($"LogiLcdIsButtonPressed Exception: {ex}");
            return 0;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "LogiLcdColorSetBackground", CallConvs = [typeof(CallConvCdecl)])]
    public static byte SetColorBackground(IntPtr bitmap)
    {
        try
        {
            EnsureShim();
            return Report("LogiLcdColorSetBackground", _shim!.SetColorBackground(bitmap));
        }
        catch (Exception ex)
        {
            Log($"LogiLcdColorSetBackground Exception: {ex}");
            return 0;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "LogiLcdColorSetTitle", CallConvs = [typeof(CallConvCdecl)])]
    public static byte SetColorTitle(char* text, int red, int green, int blue)
    {
        try
        {
            EnsureShim();
            var value = text is null ? "" : new string(text);
            return Report($"LogiLcdColorSetTitle('{value}')", _shim!.SetColorTitle(value, red, green, blue));
        }
        catch (Exception ex)
        {
            Log($"LogiLcdColorSetTitle Exception: {ex}");
            return 0;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "LogiLcdColorSetText", CallConvs = [typeof(CallConvCdecl)])]
    public static byte SetColorText(int line, char* text, int red, int green, int blue)
    {
        try
        {
            EnsureShim();
            var value = text is null ? "" : new string(text);
            return Report($"LogiLcdColorSetText({line}, '{value}')", _shim!.SetColorText(line, value, red, green, blue));
        }
        catch (Exception ex)
        {
            Log($"LogiLcdColorSetText Exception: {ex}");
            return 0;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "LogiLcdUpdate", CallConvs = [typeof(CallConvCdecl)])]
    public static void Update()
    {
        try
        {
            EnsureShim();
            var ok = _shim!.TryUpdate(out var error);
            Log($"LogiLcdUpdate -> {(ok ? "true" : "false")} error='{error}'");
        }
        catch (Exception ex)
        {
            Log($"LogiLcdUpdate Exception: {ex}");
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "LogiLcdShutdown", CallConvs = [typeof(CallConvCdecl)])]
    public static void Shutdown()
    {
        try
        {
            EnsureShim();
            _shim!.Shutdown();
            Log("LogiLcdShutdown -> ok");
        }
        catch (Exception ex)
        {
            Log($"LogiLcdShutdown Exception: {ex}");
        }
    }
}
