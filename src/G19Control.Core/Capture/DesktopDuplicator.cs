using G19Control.Localization;
using System.Runtime.InteropServices;

namespace G19Control.Core.Capture;

/// <summary>Result of one Desktop-Duplication attempt.</summary>
public enum DuplicationResult
{
    /// <summary>A fresh frame was copied into <see cref="DesktopDuplicator.Frame"/>.</summary>
    NewFrame,

    /// <summary>The screen did not change; <see cref="DesktopDuplicator.Frame"/> keeps the last picture.</summary>
    Unchanged,

    /// <summary>Duplication is not possible here (no GPU, remote session, access denied, ...).</summary>
    Failed,
}

/// <summary>
/// Captures the primary output through the Desktop Duplication API (DXGI 1.2), the way screen
/// recorders do it. This is the fallback for everything GDI cannot read: windows rendered by the
/// GPU (browsers, games in windowed mode) and full-screen exclusive programs, which do not appear
/// in a <c>BitBlt</c> of the desktop at all.
/// </summary>
/// <remarks>
/// <para>
/// Deliberately without a NuGet package: the handful of COM interfaces are declared by hand
/// below. Only the slot order of the virtual tables matters, and only the methods that are
/// really called have a parameter list - the rest are markers so the indices stay countable.
/// </para>
/// <para>
/// The instance must be used from one thread at a time (the immediate context is not thread
/// safe). <see cref="TryCapture"/> hands out the last frame, so a caller that polls faster than
/// the screen changes does not get a black picture.
/// </para>
/// <para>
/// Frames are top-down BGRA, ready for <see cref="DesktopCapture.ScaleRegion"/>.
/// </para>
/// </remarks>
public sealed class DesktopDuplicator : IDisposable
{
    private const int D3D11SdkVersion = 7;
    private const int DriverTypeHardware = 1;
    private const int DriverTypeWarp = 5;
    private const int FormatBgra8Unorm = 87;
    private const int UsageStaging = 3;
    private const int CpuAccessRead = 0x20000;
    private const uint MapRead = 1;
    private const uint AcquireTimeoutMs = 120;

    private const int WaitTimeout = unchecked((int)0x887A0027);
    private const int AccessLost = unchecked((int)0x887A0022);

    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private IDXGIOutputDuplication? _duplication;
    private ID3D11Texture2D? _staging;
    private int _outputIndex = -1;
    private bool _haveBounds;

    public byte[]? Frame { get; private set; }

    public (int Width, int Height) Size { get; private set; }

    /// <summary>Position of the captured output inside the virtual desktop (pixels).</summary>
    public int DesktopX { get; private set; }

    public int DesktopY { get; private set; }

    /// <summary>Why the last attempt failed; <c>null</c> after a successful one.</summary>
    public string? LastError { get; private set; }

    /// <summary>True once a frame has been received at least once.</summary>
    public bool HasFrame => Frame is not null;

    /// <summary>
    /// Fetches the next picture. <paramref name="screenX"/>/<paramref name="screenY"/> name a
    /// point of the virtual desktop that must be part of the frame - used to duplicate the
    /// monitor a window lives on. Without a point the primary screen is used.
    /// </summary>
    public DuplicationResult TryCapture(int screenX = int.MinValue, int screenY = int.MinValue)
    {
        if (!EnsureDuplication(screenX, screenY))
            return DuplicationResult.Failed;

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var result = _duplication!.AcquireNextFrame(AcquireTimeoutMs, out _, out var resource);

            if (result == WaitTimeout)
            {
                LastError = null;
                return HasFrame ? DuplicationResult.Unchanged : DuplicationResult.Failed;
            }

            if (result == AccessLost)
            {
                // Mode change, UAC desktop, monitor switched off: start over with a new duplication.
                LastError = Translator.T("Bildschirm hat sich geändert, Aufnahme wird neu aufgebaut.");
                ReleaseDuplication();

                if (attempt == 0 && EnsureDuplication(screenX, screenY))
                    continue;

                return DuplicationResult.Failed;
            }

            if (result < 0)
            {
                LastError = $"Desktop Duplication: HRESULT 0x{result:X8}";
                return DuplicationResult.Failed;
            }

            if (resource is null)
            {
                _duplication!.ReleaseFrame();
                LastError = Translator.T("Desktop Duplication lieferte kein Bild.");
                return DuplicationResult.Failed;
            }

            try
            {
                CopyFrame(resource);
                LastError = null;
                return DuplicationResult.NewFrame;
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                LastError = Translator.T("Frame nicht lesbar: ") + ex.Message;
                return DuplicationResult.Failed;
            }
            finally
            {
                _duplication!.ReleaseFrame();
                Marshal.ReleaseComObject(resource);
            }
        }

        return DuplicationResult.Failed;
    }

    private void CopyFrame(ID3D11Texture2D texture)
    {
        if (_staging is null)
        {
            var (width, height) = Size;

            var description = new Texture2DDescription
            {
                Width = (uint)width,
                Height = (uint)height,
                MipLevels = 1,
                ArraySize = 1,
                Format = FormatBgra8Unorm,
                SampleCount = 1,
                SampleQuality = 0,
                Usage = UsageStaging,
                BindFlags = 0,
                CpuAccessFlags = CpuAccessRead,
                MiscFlags = 0,
            };

            var created = _device!.CreateTexture2D(ref description, IntPtr.Zero, out var staging);

            if (created < 0 || staging is null)
                throw new COMException(Translator.T("Staging-Textur nicht erstellt"), created);

            _staging = staging;
        }

        _context!.CopyResource(_staging, texture);

        var surface = (IDXGISurface1)_staging;
        var mapped = surface.Map(out var locked, MapRead);

        if (mapped < 0)
            throw new COMException(Translator.T("Staging-Textur nicht lesbar"), mapped);

        try
        {
            var (width, height) = Size;
            var stride = width * 4;
            var needed = stride * height;

            if (Frame is null || Frame.Length != needed)
                Frame = new byte[needed];

            // Die Zeilen sind auf der GPU oft breiter ausgerichtet als width * 4; deshalb wird
            // zeilenweise mit dem gemeldeten Pitch kopiert.
            var rowBytes = Math.Min(stride, (int)locked.Pitch);

            for (var y = 0; y < height; y++)
            {
                Marshal.Copy(
                    IntPtr.Add(locked.Bits, y * (int)locked.Pitch),
                    Frame,
                    y * stride,
                    rowBytes);
            }
        }
        finally
        {
            surface.Unmap();
        }
    }

    private bool EnsureDuplication(int targetX = int.MinValue, int targetY = int.MinValue)
    {
        if (_duplication is not null && !NeedsOtherOutput(targetX, targetY))
            return true;

        try
        {
            if (!EnsureDevice())
                return false;

            var dxgiDevice = (IDXGIDevice)_device!;

            if (dxgiDevice.GetAdapter(out var adapter) < 0 || adapter is null)
            {
                LastError = Translator.T("Keine Grafikkarte für Desktop Duplication gefunden.");
                return false;
            }

            // One duplication always shows exactly one monitor; with several screens the output
            // that contains the requested point has to be picked (0 is not necessarily primary).
            var index = ChooseOutput(adapter, targetX, targetY);

            if (adapter.EnumOutputs((uint)index, out var output) < 0 || output is null)
            {
                LastError = Translator.T("Kein Bildschirm an der Grafikkarte gefunden.");
                return false;
            }

            // The output is asked for as IDXGIOutput1 right away: only that one has
            // DuplicateOutput, and its own vtable (see the note further down) is all we need.
            var duplicated = output.DuplicateOutput(dxgiDevice, out var duplication);

            if (duplicated < 0 || duplication is null)
            {
                LastError = duplicated switch
                {
                    unchecked((int)0x80070005) => Translator.T("Zugriff verweigert - läuft das Spiel als Administrator?"),
                    unchecked((int)0x887A0004) => Translator.T("Grafikkarte unterstützt Desktop Duplication nicht."),
                    _ => Translator.TFormat($"Desktop Duplication nicht verfügbar (HRESULT 0x{duplicated:X8})."),
                };
                return false;
            }

            duplication.GetDesc(out var description);
            var width = (int)description.ModeDesc.Width;
            var height = (int)description.ModeDesc.Height;

            if (width <= 0 || height <= 0)
            {
                LastError = Translator.T("Bildschirmgröße nicht lesbar.");
                Marshal.ReleaseComObject(duplication);
                return false;
            }

            // Position of this output inside the virtual desktop: a window rectangle from
            // GetWindowRect can only be cut out of the frame after subtracting this origin.
            // If the description is not readable, (0,0) is a good guess for the main screen.
            DesktopX = DesktopY = 0;

            try
            {
                if (output.GetDesc(out var outputDescription) >= 0)
                {
                    DesktopX = outputDescription.Left;
                    DesktopY = outputDescription.Top;
                    _haveBounds = outputDescription.Right > outputDescription.Left
                        && outputDescription.Bottom > outputDescription.Top;
                }
            }
            catch (COMException)
            {
                // Harmless: only the crop of windows on other monitors would be off.
            }

            _duplication = duplication;
            _outputIndex = index;
            Size = (width, height);

            // A mode change invalidates the old staging texture.
            if (_staging is not null)
            {
                Marshal.ReleaseComObject(_staging);
                _staging = null;
            }

            return true;
        }
        catch (COMException ex)
        {
            LastError = "Desktop Duplication: " + ex.Message;
            ReleaseDuplication();
            return false;
        }
    }

    /// <summary>
    /// True when the point lies on another monitor than the one currently duplicated, i.e. the
    /// duplication has to be rebuilt on a different output.
    /// </summary>
    private bool NeedsOtherOutput(int targetX, int targetY)
    {
        if (targetX == int.MinValue || _outputIndex < 0 || !_haveBounds)
            return false;

        var inside = targetX >= DesktopX && targetX < DesktopX + Size.Width
            && targetY >= DesktopY && targetY < DesktopY + Size.Height;

        return !inside;
    }

    /// <summary>
    /// Picks the output whose desktop rectangle contains the requested point. Without a point
    /// (or when nothing matches) the first output is used, which is the primary screen on every
    /// ordinary system.
    /// </summary>
    private int ChooseOutput(IDXGIAdapter1 adapter, int targetX, int targetY)
    {
        if (targetX != int.MinValue)
        {
            for (var index = 0u; index < 16; index++)
            {
                if (adapter.EnumOutputs(index, out var candidate) < 0 || candidate is null)
                    break;

                var contains = false;

                try
                {
                    if (candidate.GetDesc(out var description) >= 0)
                    {
                        contains = targetX >= description.Left && targetX < description.Right
                            && targetY >= description.Top && targetY < description.Bottom;
                    }
                }
                catch (COMException)
                {
                    // Not readable - keep looking.
                }

                Marshal.ReleaseComObject(candidate);

                if (contains)
                    return (int)index;
            }
        }

        return _outputIndex >= 0 ? _outputIndex : 0;
    }

    private bool EnsureDevice()
    {
        if (_device is not null && _context is not null)
            return true;

        var created = D3D11CreateDevice(
            IntPtr.Zero, DriverTypeHardware, IntPtr.Zero, 0, IntPtr.Zero, 0, D3D11SdkVersion,
            out var device, out _, out var context);

        if (created < 0)
        {
            created = D3D11CreateDevice(
                IntPtr.Zero, DriverTypeWarp, IntPtr.Zero, 0, IntPtr.Zero, 0, D3D11SdkVersion,
                out device, out _, out context);
        }

        if (created < 0 || device is null || context is null)
        {
            LastError = Translator.TFormat($"Direct3D-Gerät nicht erstellt (HRESULT 0x{created:X8}).");
            return false;
        }

        _device = device;
        _context = context;
        return true;
    }

    private void ReleaseDuplication()
    {
        if (_staging is not null)
        {
            Marshal.ReleaseComObject(_staging);
            _staging = null;
        }

        if (_duplication is not null)
        {
            Marshal.ReleaseComObject(_duplication);
            _duplication = null;
            _outputIndex = -1;
            _haveBounds = false;
        }
    }

    public void Dispose()
    {
        ReleaseDuplication();

        if (_context is not null)
        {
            Marshal.ReleaseComObject(_context);
            _context = null;
        }

        if (_device is not null)
        {
            Marshal.ReleaseComObject(_device);
            _device = null;
        }
    }

    /// <summary>
    /// Throws the current duplication away so the next call rebuilds it. Used after a display
    /// change, a session switch or a lock screen, where the old DXGI object stays alive but only
    /// ever delivers stale or black pictures.
    /// </summary>
    public void Reset() => ReleaseDuplication();

    // ---- Interop ---------------------------------------------------------------------------
    // Method order below is the vtable order of the Windows SDK headers. Only the members that
    // are actually called carry parameters; the parameterless ones are placeholders that keep
    // the slot numbering right.

    [StructLayout(LayoutKind.Sequential)]
    private struct DxgiModeDescription
    {
        public uint Width;
        public uint Height;
        public uint Numerator;
        public uint Denominator;
        public int Format;
        public int ScanlineOrdering;
        public int Scaling;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OutputDescription
    {
        // DXGI_OUTPUT_DESC: device name (32 wide chars), desktop rect, attached flag,
        // rotation, monitor handle - 96 bytes on x64.
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)]
        public byte[] DeviceName;

        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public int AttachedToDesktop;
        public int Rotation;
        public IntPtr Monitor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OutputDuplicationDescription
    {
        public DxgiModeDescription ModeDesc;
        public int Rotation;
        public int DesktopImageInSystemMemory;
    }

    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct OutputDuplicationFrameInfo
    {
        // Only needed as storage: LastPresentTime, LastMouseUpdateTime, AccumulatedFrames,
        // RectsCoalesced, ProtectedContentVisible, MoveRect, TotalMetadataBufferSize,
        // PointerShapeBufferSize = 64 bytes on x64.
        public long LastPresentTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Texture2DDescription
    {
        public uint Width;
        public uint Height;
        public uint MipLevels;
        public uint ArraySize;
        public int Format;
        public uint SampleCount;
        public uint SampleQuality;
        public int Usage;
        public uint BindFlags;
        public uint CpuAccessFlags;
        public uint MiscFlags;
    }

    /// <summary>DXGI_MAPPED_RECT - note the pitch comes first, then the pointer.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MappedRectangle
    {
        public int Pitch;
        public IntPtr Bits;
    }

    // The interfaces are deliberately declared flat (no C# interface inheritance): the CLR walks
    // only the methods declared on the interface itself, so every base method has to be listed
    // here as a placeholder to keep the slot numbering right.

    [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIAdapter1
    {
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetPrivateData();
        void GetParent();

        [PreserveSig]
        int EnumOutputs(uint index, out IDXGIOutput1? output);

        void GetDesc();
        void CheckInterfaceSupport();
    }

    /// <summary>
    /// IDXGIOutput1. Its vtable is not the old IDXGIOutput vtable plus one method: DXGI replaced
    /// EnumDisplayModes with GetDesc and appended the *1 variants, so DuplicateOutput sits at
    /// slot 22 (three IUnknown slots plus 19 methods).
    /// </summary>
    [ComImport, Guid("00cddea8-939b-4b83-a340-a685226666cc"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIOutput1
    {
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetPrivateData();
        void GetParent();

        [PreserveSig]
        int GetDesc(out OutputDescription description);

        void GetDisplayModeList();
        void FindClosestMatchingMode();
        void WaitForVBlank();
        void TakeOwnership();
        void ReleaseOwnership();
        void GetGammaControlCapabilities();
        void SetGammaControl();
        void GetGammaControl();
        void SetDisplaySurface();
        void GetDisplaySurfaceData();
        void GetFrameStatistics();
        void GetDisplayModeList1();
        void FindClosestMatchingMode1();
        void GetDisplaySurfaceData1();

        [PreserveSig]
        int DuplicateOutput(IDXGIDevice device, out IDXGIOutputDuplication? duplication);
    }

    [ComImport, Guid("191cfac3-a341-470d-b26e-a864f428319c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIOutputDuplication
    {
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetPrivateData();
        void GetParent();

        void GetDesc(out OutputDuplicationDescription description);

        [PreserveSig]
        int AcquireNextFrame(
            uint timeoutMs,
            out OutputDuplicationFrameInfo frameInfo,
            out ID3D11Texture2D? desktopTexture);

        void GetFrameDirtyRects();
        void GetFrameMoveRects();
        void GetFramePointerShape();
        void MapDesktopSurface();
        void UnMapDesktopSurface();

        [PreserveSig]
        int ReleaseFrame();
    }

    [ComImport, Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIDevice
    {
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetPrivateData();
        void GetParent();

        [PreserveSig]
        int GetAdapter(out IDXGIAdapter1? adapter);

        void CreateSurface();
        void QueryResourceResidency();
        void SetGPUThreadPriority();
        void GetGPUThreadPriority();
    }

    /// <summary>
    /// IDXGISurface1. Like the adapter and the output, DXGI does not hand out the base interface
    /// when asked for it - a plain <c>(IDXGISurface)</c> cast of a D3D11 texture fails with
    /// E_NOINTERFACE, the *1 variant works. Map/Unmap sit at the same slots.
    /// </summary>
    [ComImport, Guid("4ae63092-6327-4c1b-80ae-bfe12ea32b86"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGISurface1
    {
        void SetPrivateData();
        void SetPrivateDataInterface();
        void GetPrivateData();
        void GetParent();
        void GetDevice();
        void GetDesc();

        [PreserveSig]
        int Map(out MappedRectangle lockedRectangle, uint flags);

        void Unmap();
        void GetDC();
        void ReleaseDC();
    }

    [ComImport, Guid("db6f6ddb-ac77-4e88-8253-819df9bbf140"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ID3D11Device
    {
        void CreateBuffer();
        void CreateTexture1D();

        [PreserveSig]
        int CreateTexture2D(
            ref Texture2DDescription description, IntPtr initialData, out ID3D11Texture2D? texture);
    }

    [ComImport, Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ID3D11Texture2D
    {
        // Only ever used as a resource handle, never called.
        void GetDevice();
    }

    [ComImport, Guid("c0bfa96c-e089-44fb-8eaf-26f8796190da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ID3D11DeviceContext
    {
        void GetDevice();
        void GetPrivateData();
        void SetPrivateData();
        void SetPrivateDataInterface();
        void VSSetConstantBuffers();
        void PSSetShaderResources();
        void PSSetShader();
        void PSSetSamplers();
        void VSSetShader();
        void DrawIndexed();
        void Draw();
        void Map();
        void Unmap();
        void PSSetConstantBuffers();
        void IASetInputLayout();
        void IASetVertexBuffers();
        void IASetIndexBuffer();
        void DrawIndexedInstanced();
        void DrawInstanced();
        void GSSetConstantBuffers();
        void GSSetShader();
        void IASetPrimitiveTopology();
        void VSSetShaderResources();
        void VSSetSamplers();
        void Begin();
        void End();
        void GetData();
        void SetPredication();
        void GSSetShaderResources();
        void GSSetSamplers();
        void OMSetRenderTargets();
        void OMSetRenderTargetsAndUnorderedAccessViews();
        void OMSetBlendState();
        void OMSetDepthStencilState();
        void SOSetTargets();
        void DrawAuto();
        void DrawIndexedInstancedIndirect();
        void DrawInstancedIndirect();
        void Dispatch();
        void DispatchIndirect();
        void RSSetState();
        void RSSetViewports();
        void RSSetScissorRects();
        void CopySubresourceRegion();

        void CopyResource(ID3D11Texture2D destination, ID3D11Texture2D source);
    }

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(
        IntPtr adapter,
        int driverType,
        IntPtr software,
        uint flags,
        IntPtr featureLevels,
        uint featureLevelCount,
        uint sdkVersion,
        out ID3D11Device? device,
        out int featureLevel,
        out ID3D11DeviceContext? immediateContext);
}
