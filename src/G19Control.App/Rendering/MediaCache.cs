using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using G19Control.App.Localization;
using G19Control.Core.Capture;
using G19Control.Core.Video;

namespace G19Control.App.Rendering;

/// <summary>
/// Loads images (including animated GIFs) and runs video files as small frame pumps for LCD
/// widgets and layer backgrounds.
/// </summary>
/// <remarks>
/// <para>
/// The UI thread must never decode a video: a 1080p frame costs around ten milliseconds, which
/// would stall the whole window at ten frames per second. Every video therefore gets a background
/// thread that publishes only the newest frozen frame; the renderer just draws whatever is there.
/// </para>
/// <para>
/// GIFs are decoded once and their frame delays are read from the file, because WPF's
/// <see cref="BitmapFrame"/> does not expose the GIF timing.
/// </para>
/// <para>
/// Entries are validated by file size and write time, so replacing an image or video while the app
/// runs is picked up on the next frame.
/// </para>
/// </remarks>
internal static class MediaCache
{
    // Bounded so a plugin that invents new file names cannot grow the shared cache without limit.
    // Active entries are touched on every draw, so the least recently used ones are evicted first.
    private const int MaxImageEntries = 64;
    private const int MaxVideoEntries = 8;

    private static readonly BoundedResourceCache<Entry> Images = new(MaxImageEntries);
    private static readonly BoundedResourceCache<Entry> Videos = new(MaxVideoEntries);

    /// <summary>An image or the current GIF frame at wall-clock time, or null.</summary>
    public static ImageSource? Image(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        try
        {
            var full = Path.GetFullPath(path);
            var entry = Get(Images, full, full, static p => new ImageEntry(p));

            return entry switch
            {
                ImageEntry image => image.FrameAt(Stopwatch.GetTimestamp()),
                _ => null,
            };
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException
                                       or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Refresh rate an image needs: GIFs report their shortest frame delay, still images return 0.
    /// The value is capped at 30 because that is the LCD target; faster GIFs simply repeat frames.
    /// </summary>
    public static int ImageFrameRate(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return 0;

        try
        {
            var full = Path.GetFullPath(path);
            var entry = Get(Images, full, full, static p => new ImageEntry(p));

            return entry is ImageEntry { IsAnimated: true } image
                ? Math.Clamp(1000 / Math.Max(20, image.ShortestDelay), 1, 30)
                : 0;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException
                                       or ArgumentException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>The newest frame of a video file, or null while the decoder is still starting.</summary>
    public static ImageSource? Video(string path, bool loop = true, int fps = 30)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        try
        {
            var full = Path.GetFullPath(path);
            var rate = Math.Clamp(fps, 1, 60);

            // The key carries the loop flag and the target rate because one file can be used as a
            // looping background and as a one-shot widget at the same time. The stamp must still
            // come from the real file - otherwise the file never matches and a new decoder thread
            // starts on every frame.
            var key = $"{full}|{(loop ? "loop" : "once")}|{rate}";
            var entry = Get(Videos, key, full, p => new VideoEntry(p, loop, rate));

            return (entry as VideoEntry)?.Frame;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException
                                       or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Opens a video with an explicitly owned handle. Python clips use this instead of the shared
    /// cache: their decoder must end with <c>video_stop</c>, a replacement or page unload, not only
    /// with a global cache clear.
    /// </summary>
    public static VideoHandle OpenVideo(string path, bool loop = true, int fps = 30)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException(UiLanguage.T("Kein Videopfad angegeben."), nameof(path));

        return new VideoHandle(Path.GetFullPath(path), loop, Math.Clamp(fps, 1, 60));
    }

    /// <summary>Stops all video threads and forgets every decoded image.</summary>
    public static void Clear()
    {
        Images.Clear();
        Videos.Clear();
    }

    private static Entry Get(
        BoundedResourceCache<Entry> cache, string key, string path, Func<string, Entry> factory)
    {
        var stamp = FileStamp.Of(path);
        return cache.Get(key, () => factory(path), candidate => candidate.Matches(path, stamp));
    }

    private abstract class Entry : IDisposable
    {
        protected Entry(string path)
        {
            SourcePath = path;
            Stamp = FileStamp.Of(path);
        }

        protected string SourcePath { get; }

        protected FileStamp Stamp { get; }

        public bool Matches(string path, FileStamp stamp) =>
            string.Equals(SourcePath, path, StringComparison.OrdinalIgnoreCase) && Stamp.Equals(stamp);

        public abstract void Dispose();
    }

    private readonly record struct FileStamp(bool Exists, long Length, long WriteTicks)
    {
        public static FileStamp Of(string path)
        {
            try
            {
                var info = new FileInfo(path);

                return info.Exists
                    ? new FileStamp(true, info.Length, info.LastWriteTimeUtc.Ticks)
                    : default;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return default;
            }
        }
    }

    /// <summary>A still image or a fully composited animated GIF.</summary>
    private sealed class ImageEntry : Entry
    {
        private readonly BitmapSource?[] _frames;
        private readonly GifImage? _gif;
        private readonly long _started = Stopwatch.GetTimestamp();

        public ImageEntry(string path) : base(path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    _frames = [];
                    return;
                }

                var extension = Path.GetExtension(path);

                if (extension.Equals(".gif", StringComparison.OrdinalIgnoreCase)
                    && GifImage.TryLoad(path, out var gif))
                {
                    _gif = gif;
                    _frames = [];
                    return;
                }

                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(path);
                bitmap.EndInit();
                bitmap.Freeze();

                _frames = [bitmap];
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException
                                           or FileFormatException or ArgumentException)
            {
                _frames = [];
            }
        }

        /// <summary>Shortest GIF frame delay in milliseconds (still images report 1000).</summary>
        public int ShortestDelay => _gif?.ShortestDelay ?? 1000;

        /// <summary>True for a GIF with more than one composited frame.</summary>
        public bool IsAnimated => _gif?.IsAnimated == true;

        public ImageSource? FrameAt(long timestamp) =>
            _gif is not null
                ? _gif.FrameAt(timestamp, _started)
                : _frames.Length == 0 ? null : _frames[0];

        public override void Dispose()
        {
            Array.Clear(_frames);
        }
    }

    /// <summary>Decodes a video on its own thread and keeps the newest LCD-sized frame.</summary>
    private sealed class VideoEntry : Entry
    {
        private readonly Thread _thread;
        private volatile bool _running = true;
        private ImageSource? _frame;
        private string? _error;

        public VideoEntry(string path, bool loop, int fps) : base(path)
        {
            _thread = new Thread(() => Run(path, loop, fps))
            {
                IsBackground = true,
                Name = "g19-media-video",
                Priority = ThreadPriority.BelowNormal,
            };

            _thread.Start();
        }

        public ImageSource? Frame => Volatile.Read(ref _frame);

        public string? Error => _error;

        /// <summary>
        /// Plays with the timestamps from the decoder instead of sleeping a fixed time per frame.
        /// That keeps the real duration of the clip, drops frames when the requested rate is lower
        /// than the file rate, and never slows a 30 or 60 fps file down to the old 15 fps cap.
        /// </summary>
        private void Run(string path, bool loop, int fps)
        {
            try
            {
                using var player = new VideoPlayer(path);

                if (!player.Open())
                {
                    _error = player.LastError;
                    return;
                }

                var clock = Stopwatch.StartNew();
                var pacer = new VideoPacer(fps);

                while (_running)
                {
                    if (!player.TryReadFrame(out var bgra))
                    {
                        if (player.EndOfStream)
                        {
                            if (!loop)
                                return;

                            if (!player.Rewind())
                                return;

                            pacer.Reset();
                            clock.Restart();
                            continue;
                        }

                        if (player.LastError is { } problem)
                        {
                            _error = problem;
                            return;
                        }

                        Thread.Sleep(5);
                        continue;
                    }

                    if (bgra is null)
                    {
                        Thread.Sleep(5);
                        continue;
                    }

                    // With a 30 fps target a 60 fps file is decoded but only every second picture
                    // is published. No sleep here: the next timestamp decides the pace.
                    if (pacer.Accept(player.LastTimestamp) is not { } due)
                        continue;

                    if (!WaitUntil(clock, due))
                        return;

                    var frame = BitmapSource.Create(
                        DesktopCapture.LcdWidth,
                        DesktopCapture.LcdHeight,
                        96,
                        96,
                        PixelFormats.Bgra32,
                        null,
                        bgra,
                        DesktopCapture.LcdWidth * 4);

                    frame.Freeze();
                    Volatile.Write(ref _frame, frame);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException)
            {
                _error = ex.Message;
            }
            finally
            {
                _running = false;
            }
        }

        /// <summary>Sleeps in small slices so stopping a video does not wait for a long frame gap.</summary>
        private bool WaitUntil(Stopwatch clock, TimeSpan due)
        {
            while (_running)
            {
                var wait = due - clock.Elapsed;

                if (wait <= TimeSpan.Zero)
                    return true;

                Thread.Sleep(wait > TimeSpan.FromMilliseconds(40) ? 40 : (int)Math.Ceiling(wait.TotalMilliseconds));
            }

            return false;
        }

        private int _disposed;

        public override void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            _running = false;
            if (Thread.CurrentThread != _thread)
                _thread.Join(1500);

            // A frame published just before the stop must not keep a decoded bitmap alive.
            Volatile.Write(ref _frame, null);
        }
    }

    /// <summary>
    /// An explicitly owned decoder. Disposing it stops the background thread and releases the
    /// newest frame; unlike <see cref="Video"/> it is never kept in the shared image cache.
    /// </summary>
    public sealed class VideoHandle : IDisposable
    {
        private readonly VideoEntry _entry;
        private int _disposed;

        internal VideoHandle(string path, bool loop, int fps) => _entry = new VideoEntry(path, loop, fps);

        public ImageSource? Frame => Volatile.Read(ref _disposed) == 0 ? _entry.Frame : null;

        public string? Error => _entry.Error;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            _entry.Dispose();
        }
    }
}
