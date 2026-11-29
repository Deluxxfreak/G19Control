using G19Control.Localization;
namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Byte-exact host copy of all 256 onboard pages. The file is written to a temporary name first
/// and published with an atomic rename, so a crashed save never leaves a half-written backup.
/// </summary>
public static class ProfileContainerRecovery
{
    public static string DefaultDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "G19Control",
        "recovery");

    public static string DefaultPath => Path.Combine(DefaultDirectory, "onboard-latest.bin");

    /// <summary>Saves a verified 64 KiB image. Existing backups are replaced only after the new file is complete.</summary>
    public static bool TrySave(byte[] image, string? path, out string savedPath, out string error)
    {
        savedPath = path ?? DefaultPath;
        if (image is null || image.Length != ContainerConstants.TotalSize)
        {
            error = $"Die Sicherung braucht genau {ContainerConstants.TotalSize} Bytes";
            return false;
        }

        string? temporary = null;
        try
        {
            var fullPath = Path.GetFullPath(savedPath);
            var directory = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(directory))
            {
                error = Translator.T("Ungültiger Sicherungspfad");
                return false;
            }

            Directory.CreateDirectory(directory);
            temporary = fullPath + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllBytes(temporary, image);

            // The published copy is the one that was actually read back from disk.
            if (!File.ReadAllBytes(temporary).AsSpan().SequenceEqual(image))
            {
                error = Translator.T("Die temporäre Sicherung ist nicht bytegenau");
                return false;
            }

            File.Move(temporary, fullPath, overwrite: true);
            temporary = null;
            savedPath = fullPath;
            error = "";
            return true;
        }
        catch (Exception ex)
        {
            error = Translator.T("Sicherung fehlgeschlagen: ") + ex.Message;
            return false;
        }
        finally
        {
            if (temporary is not null && File.Exists(temporary))
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (IOException)
                {
                    // A leftover temp file is harmless; the published backup is still valid.
                }
            }
        }
    }

    /// <summary>Loads a previously saved image; a truncated or oversized file is rejected.</summary>
    public static bool TryLoad(string? path, out byte[] image, out string error)
    {
        var fullPath = Path.GetFullPath(path ?? DefaultPath);
        image = [];
        try
        {
            if (!File.Exists(fullPath))
            {
                error = Translator.T("Keine Sicherung vorhanden: ") + fullPath;
                return false;
            }

            var stored = File.ReadAllBytes(fullPath);
            if (stored.Length != ContainerConstants.TotalSize)
            {
                error = $"Sicherung hat {stored.Length} Bytes statt {ContainerConstants.TotalSize}";
                return false;
            }

            image = stored;

            error = "";
            return true;
        }
        catch (Exception ex)
        {
            image = [];
            error = Translator.T("Sicherung konnte nicht gelesen werden: ") + ex.Message;
            return false;
        }
    }

    /// <summary>Keeps one named backup per sync so an older known-good copy is not overwritten.</summary>
    public static string CreateTimestampedPath(DateTimeOffset timestamp, string? directory = null) =>
        Path.Combine(
            directory ?? DefaultDirectory,
            $"onboard-{timestamp.UtcDateTime:yyyyMMdd-HHmmss}-{timestamp.ToUnixTimeMilliseconds()}.bin");
}
