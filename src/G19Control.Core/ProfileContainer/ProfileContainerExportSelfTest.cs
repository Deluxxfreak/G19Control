using G19Control.Localization;
using System.Buffers.Binary;
using System.IO.Compression;
using G19Control.Core.Lcd;
using G19Control.Core.Macros;
using G19Control.Core.Profiles;

namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Headless export checks. Only a temporary directory is written; no layout, profile file or device.
/// </summary>
public static class ProfileContainerExportSelfTest
{
    private static readonly byte[] ContainerUuid =
        UuidUtil.ParseCanonical("11112222-3333-4444-5555-666677778888");

    private static readonly DateTimeOffset FixedTime = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);

    public static IReadOnlyList<string> Run(out bool allPassed)
    {
        var lines = new List<string>();
        var passed = true;

        void Check(string name, bool condition, string? detail = null)
        {
            if (!condition)
                passed = false;

            lines.Add(Translator.TFormat($"{(condition ? "PASS" : "FAIL")} {name}{(string.IsNullOrEmpty(detail) ? "" : " – " + detail)}"));
        }

        var root = Path.Combine(
            Path.GetTempPath(), "g19-export-selftest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            // All five PNG filters must produce the same derived image for a constant source.
            byte[]? reference = null;
            var filtersOk = true;
            for (byte filter = 0; filter <= 4; filter++)
            {
                var source = MakePng(160, 120, filter, 0x22, 0x44, 0x66, 0xFF);
                var before = source.ToArray();
                if (!PngMediaDeriver.TryDerive(source, out var derived, out var error))
                {
                    filtersOk = false;
                    lines.Add(Translator.T("FAIL PNG filter ") + filter + " – " + error);
                    continue;
                }

                reference ??= derived;
                filtersOk &= derived.AsSpan().SequenceEqual(reference)
                    && ReadPngSize(derived) == (320, 240)
                    && source.AsSpan().SequenceEqual(before);
            }

            Check(Translator.T("PNG derivation supports filters 0-4 and keeps the source"), filtersOk);
            Check(
                Translator.T("PNG derivation rejects malformed input"),
                !PngMediaDeriver.TryDerive([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], out _, out _)
                && !PngMediaDeriver.TryDerive([0xFF, 0xD8, 0xFF, 0xE0, 0, 0], out _, out _));

            var logoPath = Path.Combine(root, "logo.png");
            var copyPath = Path.Combine(root, "copy.png");
            var videoPath = Path.Combine(root, "clip.mp4");
            var photoPath = Path.Combine(root, "photo.jpg");
            var gifPath = Path.Combine(root, "anim.gif");
            var logo = MakePng(160, 120, 4, 0x12, 0x34, 0x56, 0xFF);
            File.WriteAllBytes(logoPath, logo);
            File.WriteAllBytes(copyPath, logo);
            File.WriteAllBytes(videoPath, [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p']);
            File.WriteAllBytes(photoPath, [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10]);
            File.WriteAllBytes(gifPath, [0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 1, 2, 3]);

            var profiles = new ProfileSettings
            {
                ActiveId = "M1",
                Profiles =
                [
                    new Profile { Id = "M1", Name = "Basis", Backlight = "7E0015", Brightness = 80 },
                    new Profile { Id = "M2", Name = Translator.T("Ziel"), Backlight = "0060C0", Brightness = 60 },
                ],
            };
            var macros = new MacroLibrary
            {
                Macros = [new Macro { Id = "K1", Name = "Test", Steps = [] }],
            };
            var baseLayout = new LcdLayout
            {
                Name = "Basis",
                Widgets =
                [
                    new LcdWidget { Kind = LcdWidgetKind.Image, ImagePath = "logo.png" },
                    new LcdWidget { Kind = LcdWidgetKind.Image, ImagePath = "copy.png" },
                    new LcdWidget { Kind = LcdWidgetKind.Video, ImagePath = "clip.mp4" },
                    new LcdWidget { Kind = LcdWidgetKind.Gif, ImagePath = "anim.gif" },
                    new LcdWidget { Kind = LcdWidgetKind.Image, ImagePath = "photo.jpg" },
                    new LcdWidget { Kind = LcdWidgetKind.Image, ImagePath = "missing.png" },
                ],
                Layers =
                [
                    new LcdLayer
                    {
                        Name = "Hintergrund",
                        BackgroundImage = "logo.png",
                        BackgroundVideo = "clip.mp4",
                    },
                ],
            };
            var secondLayout = new LcdLayout
            {
                Name = Translator.T("Ziel"),
                Widgets = [new LcdWidget { Kind = LcdWidgetKind.Image, ImagePath = "logo.png" }],
            };
            var layouts = new Dictionary<string, IReadOnlyDictionary<string, LcdLayout>>(StringComparer.Ordinal)
            {
                ["M1"] = new Dictionary<string, LcdLayout>(StringComparer.OrdinalIgnoreCase) { ["Basis"] = baseLayout },
                ["M2"] = new Dictionary<string, LcdLayout>(StringComparer.OrdinalIgnoreCase) { [Translator.T("Ziel")] = secondLayout },
            };

            ContainerExportRequest Request() => new()
            {
                Profiles = profiles,
                Macros = macros,
                Layouts = layouts,
                ContainerUuid = ContainerUuid,
                Generation = 7,
                TimestampUtc = FixedTime,
                MediaBaseDirectory = root,
            };

            ContainerExportResult? result = null;
            try
            {
                result = ProfileContainerExporter.Export(Request());
                Check(Translator.T("Export succeeds"), result?.Success == true, result?.Error);
                Check(Translator.T("Export creates a 64 KiB image"), result?.Image?.Length == ContainerConstants.TotalSize);
                Check(Translator.T("Original media stays untouched"), File.ReadAllBytes(logoPath).AsSpan().SequenceEqual(logo));
                Check(
                    Translator.T("Exported image is a 320x240 PNG"),
                    result?.Resources.Any(item => item.Embedded && item.Derived && ReadPngSize(item.Bytes) == (320, 240)) == true);
                Check(
                    Translator.T("Identical media are deduplicated"),
                    result?.Resources.Count(item => item.Embedded && item.Derived) == 1,
                    Translator.T("embedded derived: ") + result?.Resources.Count(item => item.Embedded && item.Derived));
                Check(
                    Translator.T("Videos stay external by default"),
                    result?.Resources.Count(item => item.Type == ContainerConstants.ResourceTypeVideo && !item.Embedded) == 1
                    && result?.Resources.All(item => item.Type != ContainerConstants.ResourceTypeVideo || !item.Embedded) == true);
                Check(
                    Translator.T("Unsupported and missing media are warnings"),
                    result?.Warnings.Any(warning => warning.Contains(Translator.T("nicht gefunden"), StringComparison.Ordinal)) == true
                    && result?.Warnings.Any(warning => warning.Contains(Translator.T("nicht abgeleitet"), StringComparison.Ordinal)) == true);

                var second = ProfileContainerExporter.Export(Request());
                Check(
                    Translator.T("Export is reproducible"),
                    second.Success && result?.Image is not null && second.Image is not null
                    && result.Image.AsSpan().SequenceEqual(second.Image.AsSpan()));
            }
            catch (Exception ex)
            {
                Check(Translator.T("Export run"), false, ex.ToString());
            }

            string? loadError = null;
            if (result?.Image is not null && ProfileContainerLoader.TryLoad(result.Image, out var load, out loadError)
                && load?.Selected is not null)
            {
                var container = load.Selected;
                Check(Translator.T("Exported image loads"), true);
                Check(Translator.T("Exported mode matches the result"), container.Header.Mode == (byte)result.Mode);
                Check(Translator.T("Exported container keeps one active profile"), container.ActiveProfile is not null);
                Check(Translator.T("Embedded resources are present"), container.Resources.Count == 2);

                var document = container.Profiles.First(item => item.Entry.Name == "Basis").Document;
                Check(
                    Translator.T("Super-JSON maps both paths to one resource"),
                    document.Resources.Images.TryGetValue("logo.png", out var logoId)
                    && document.Resources.Images.TryGetValue("copy.png", out var copyId)
                    && logoId == copyId);
                Check(Translator.T("Super-JSON maps animations"), document.Resources.Animations.ContainsKey("anim.gif"));
                Check(
                    Translator.T("Super-JSON leaves external media out"),
                    document.Resources.Videos.Count == 0
                    && !document.Resources.Images.ContainsKey("photo.jpg")
                    && !document.Resources.Images.ContainsKey("missing.png"));

                var extracted = Path.Combine(root, "extracted");
                var imported = ProfileContainerImporter.Import(new ContainerImportRequest
                {
                    Container = container,
                    ResourceDirectory = extracted,
                });
                Check(Translator.T("Round-trip import succeeds"), imported.Success, imported.Error);
                Check(
                    Translator.T("Round-trip extracts embedded media"),
                    imported.ExtractedResources.Count == 2
                    && imported.ExtractedResources.Values.Any(path => ReadPngSize(File.ReadAllBytes(path)) == (320, 240)));
                Check(Translator.T("Round-trip keeps host profile ids"), imported.Profiles?.ActiveId == "M1");

                var importedLayout = imported.ImportedProfiles[0].Layouts["Basis"];
                Check(
                    Translator.T("Round-trip rewrites both widget paths"),
                    importedLayout.Widgets[0].ImagePath == importedLayout.Widgets[1].ImagePath
                    && importedLayout.Widgets[0].ImagePath.EndsWith(".png", StringComparison.Ordinal));
                Check(
                    Translator.T("Round-trip rewrites layer background"),
                    importedLayout.Layers[0].BackgroundImage == importedLayout.Widgets[0].ImagePath);
                Check(
                    Translator.T("Round-trip leaves external paths alone"),
                    importedLayout.Widgets[2].ImagePath == "clip.mp4"
                    && importedLayout.Layers[0].BackgroundVideo == "clip.mp4"
                    && importedLayout.Widgets[4].ImagePath == "photo.jpg"
                    && importedLayout.Widgets[5].ImagePath == "missing.png");
                Check(
                    Translator.T("Round-trip shares the resource across profiles"),
                    imported.ImportedProfiles[1].Layouts[Translator.T("Ziel")].Widgets[0].ImagePath
                    == importedLayout.Widgets[0].ImagePath);
            }
            else
            {
                Check(Translator.T("Exported image loads"), false, loadError);
            }

            try
            {
                var empty = ProfileContainerExporter.Export(new ContainerExportRequest
                {
                    Profiles = new ProfileSettings(),
                    Macros = macros,
                });
                Check(Translator.T("Empty export is rejected"), !empty.Success && empty.Error is not null);

                var badUuid = ProfileContainerExporter.Export(new ContainerExportRequest
                {
                    Profiles = profiles,
                    Macros = macros,
                    ContainerUuid = [1, 2, 3],
                });
                Check(Translator.T("Bad container UUID is rejected"), !badUuid.Success && badUuid.Error is not null);
            }
            catch (Exception ex)
            {
                Check(Translator.T("Export error handling"), false, ex.ToString());
            }
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // A locked temp directory must not mask the actual test result.
            }
        }

        allPassed = passed;
        return lines;
    }

    private static (int Width, int Height) ReadPngSize(byte[] png)
    {
        if (png.Length < 33 || png[0] != 0x89 || png[1] != 0x50 || png[2] != 0x4E || png[3] != 0x47
            || png[4] != 0x0D || png[5] != 0x0A || png[6] != 0x1A || png[7] != 0x0A)
            return (0, 0);

        return ((int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4)),
            (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4)));
    }

    /// <summary>Creates a minimal 8-bit RGBA PNG with a chosen row filter for the test only.</summary>
    private static byte[] MakePng(int width, int height, byte filter, byte r, byte g, byte b, byte a)
    {
        const int channels = 4;
        var stride = width * channels;
        var raw = new byte[(stride + 1) * height];
        var original = new byte[stride];
        for (var x = 0; x < width; x++)
        {
            original[x * channels] = r;
            original[x * channels + 1] = g;
            original[x * channels + 2] = b;
            original[x * channels + 3] = a;
        }

        var previous = new byte[stride];
        for (var y = 0; y < height; y++)
        {
            var row = y * (stride + 1);
            raw[row] = filter;
            for (var i = 0; i < stride; i++)
            {
                var left = i >= channels ? original[i - channels] : (byte)0;
                var up = previous[i];
                var upLeft = i >= channels ? previous[i - channels] : (byte)0;
                var predictor = filter switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (left + up) >> 1,
                    4 => Paeth(left, up, upLeft),
                    _ => 0,
                };
                raw[row + 1 + i] = (byte)(original[i] - predictor);
            }

            original.CopyTo(previous, 0);
        }

        byte[] compressed;
        using (var output = new MemoryStream())
        {
            using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
                zlib.Write(raw);

            compressed = output.ToArray();
        }

        var header = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), (uint)height);
        header[8] = 8;
        header[9] = 6;

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        WriteChunk(png, "IHDR"u8, header);
        WriteChunk(png, "IDAT"u8, compressed);
        WriteChunk(png, "IEND"u8, []);
        return png.ToArray();
    }

    private static byte Paeth(byte left, byte up, byte upLeft)
    {
        var p = left + up - upLeft;
        var pa = Math.Abs(p - left);
        var pb = Math.Abs(p - up);
        var pc = Math.Abs(p - upLeft);
        return pa <= pb && pa <= pc ? left : pb <= pc ? up : upLeft;
    }

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> type, byte[] data)
    {
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(size, (uint)data.Length);
        stream.Write(size);
        stream.Write(type);
        stream.Write(data);

        var crcData = new byte[4 + data.Length];
        type.CopyTo(crcData);
        data.CopyTo(crcData, 4);
        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32.Compute(crcData));
        stream.Write(crc);
    }
}
