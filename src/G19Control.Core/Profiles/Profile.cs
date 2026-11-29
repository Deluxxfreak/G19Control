using G19Control.Localization;
using G19Control.Core.Lcd;
using G19Control.Core.Macros;

namespace G19Control.Core.Profiles;

/// <summary>
/// One profile: everything the app restores when the user switches to it (backlight colour,
/// LCD brightness, later the G-key map).
/// </summary>
public sealed class Profile
{
    /// <summary>Stable id; new profiles get "P4", "P5", ... and never change it again.</summary>
    public string Id { get; set; } = "M1";

    public string Name { get; set; } = Translator.T("Standard");

    /// <summary>Backlight colour as "RRGGBB".</summary>
    public string Backlight { get; set; } = "7E0015";

    /// <summary>LCD brightness 0-100.</summary>
    public int Brightness { get; set; } = 100;

    /// <summary>Keyboard backlight brightness 0-100; scales <see cref="Backlight"/>.</summary>
    public int KeyBrightness { get; set; } = 100;

    /// <summary>
    /// Key actions of this profile: "G1".."G12" to a text understood by
    /// <see cref="G19Control.Core.Actions.KeyAction"/> ("macro:K1", "key:Ctrl+Alt+F5",
    /// "profile:next", "app:\"C:\Path\Tool.exe\" --arg"); see docs/macros.md.
    /// </summary>
    public Dictionary<string, string> Actions { get; set; } = [];

    /// <summary>
    /// Structured playback options per G-key ("G1".."G12"). Old files without this field simply
    /// use the macro's own repeat setting through <see cref="MacroRepeatOverride.UseMacro"/>.
    /// </summary>
    public Dictionary<string, MacroBindingOptions> MacroBindings { get; set; } = [];

    public Profile Clone() => new()
    {
        Id = Id,
        Name = Name,
        Backlight = Backlight,
        Brightness = Brightness,
        KeyBrightness = KeyBrightness,
        Actions = new Dictionary<string, string>(Actions),
        MacroBindings = (MacroBindings ?? []).ToDictionary(pair => pair.Key, pair => pair.Value.Clone()),
    };
}

/// <summary>Per-G-key override for a macro action, stored in <c>profiles.json</c>.</summary>
public sealed class MacroBindingOptions
{
    /// <summary><see cref="MacroRepeatOverride.UseMacro"/> means "take the macro's setting".</summary>
    public MacroRepeatOverride RepeatMode { get; set; } = MacroRepeatOverride.UseMacro;

    public int RepeatCount { get; set; } = MacroPlaybackRules.MinRepeatCount;

    public MacroBindingOptions Clone() => new()
    {
        RepeatMode = RepeatMode,
        RepeatCount = RepeatCount,
    };

    public void Normalize()
    {
        if (!Enum.IsDefined(RepeatMode))
            RepeatMode = MacroRepeatOverride.UseMacro;

        RepeatCount = MacroPlaybackRules.NormalizeRepeatCount(RepeatCount);
    }
}

/// <summary>
/// Timing of the M-LED animation, adjustable in the app. All values in milliseconds.
/// </summary>
public sealed class LedAnimationSettings
{
    /// <summary>Length of the two short pulses that announce the start of the sequence.</summary>
    public int ShortPulseMs { get; set; } = 120;

    /// <summary>Length of the two long pulses that end the sequence.</summary>
    public int LongPulseMs { get; set; } = 600;

    /// <summary>How long one digit is shown and how long the pause after it lasts.</summary>
    public int DigitHoldMs { get; set; } = 1000;

    public LedAnimationSettings Clone() => new()
    {
        ShortPulseMs = ShortPulseMs,
        LongPulseMs = LongPulseMs,
        DigitHoldMs = DigitHoldMs,
    };

    public void Normalize()
    {
        ShortPulseMs = Math.Clamp(ShortPulseMs, 40, 2000);
        LongPulseMs = Math.Clamp(LongPulseMs, 100, 5000);
        DigitHoldMs = Math.Clamp(DigitHoldMs, 200, 5000);
    }
}

/// <summary>
/// Root object of <c>%APPDATA%\G19Control\profiles.json</c>. Profiles are an ordered list:
/// the position (1-based) is the number the user can jump to, and M1/M3 walk through it.
/// </summary>
public sealed class ProfileSettings
{
    /// <summary>
    /// Schema version; 2 replaced the fixed M-states with an open profile list, 3 added
    /// <see cref="Profile.MacroBindings"/> for per-G-key repeat settings.
    /// </summary>
    public const int CurrentVersion = 3;

    /// <summary>Schema version, so later releases can migrate old files.</summary>
    public int Version { get; set; } = CurrentVersion;

    /// <summary>
    /// UI language, stored in <c>profiles.json</c> so a future installer can preseed it.
    /// German is the default; any unknown value falls back to German on load.
    /// </summary>
    public string Language { get; set; } = "de";

    public string ActiveId { get; set; } = "M1";

    public List<Profile> Profiles { get; set; } = [];

    public LedAnimationSettings Led { get; set; } = new();

    /// <summary>
    /// Fixed OSD source: active video with a Windows fallback. Kept in the file for compatibility;
    /// old values are migrated to Video on load and there is no UI control any more.
    /// </summary>
    public LcdVolumeSource OsdVolumeSource { get; set; } = LcdMediaOverlay.DefaultSource;

    /// <summary>Fixed OSD lifetime in ms; old values are migrated to 3 s on load.</summary>
    public int OsdDurationMs { get; set; } = (int)LcdMediaOverlay.DefaultDuration.TotalMilliseconds;

    /// <summary>
    /// Stable key of the last explicitly selected card/plugin page. Built-ins, applet, video,
    /// mirror and manual/test modes are never persisted; an unknown key simply falls back to
    /// auto-rotation on the next start.
    /// </summary>
    public string? LastPageKey { get; set; }

    public Profile? Find(string? id) => id is null ? null : Profiles.FirstOrDefault(p => p.Id == id);

    public Profile? Active => Find(ActiveId);

    /// <summary>Zero-based position of the active profile.</summary>
    public int ActiveIndex => Math.Max(0, Profiles.FindIndex(p => p.Id == ActiveId));

    /// <summary>Three profiles with the factory colours; used on first start and as the base set.</summary>
    public static ProfileSettings CreateDefault() => new()
    {
        ActiveId = "M1",
        Profiles =
        [
            new Profile { Id = "M1", Name = Translator.T("Standard"), Backlight = "7E0015", Brightness = 100 },
            new Profile { Id = "M2", Name = "Arbeit", Backlight = "0060C0", Brightness = 100 },
            new Profile { Id = "M3", Name = "Gaming", Backlight = "00A050", Brightness = 100 },
        ],
    };

    /// <summary>Adds a profile at the end of the list and returns it.</summary>
    public Profile Add(string? name = null, string? backlight = null)
    {
        var profile = new Profile
        {
            Id = NextId(),
            Name = string.IsNullOrWhiteSpace(name) ? Translator.TFormat($"Profil {Profiles.Count + 1}") : name.Trim(),
            Backlight = NormalizeHex(backlight),
            Brightness = 100,
            KeyBrightness = 100,
        };

        Profiles.Add(profile);
        return profile;
    }

    /// <summary>Removes a profile; the list always keeps at least one entry.</summary>
    public bool Remove(string? id)
    {
        if (id is null || Profiles.Count <= 1)
            return false;

        var index = Profiles.FindIndex(p => p.Id == id);
        if (index < 0)
            return false;

        Profiles.RemoveAt(index);

        if (ActiveId == id)
            ActiveId = Profiles[Math.Clamp(index - 1, 0, Profiles.Count - 1)].Id;

        return true;
    }

    /// <summary>Next free id, one number above the highest existing suffix ("M3" → "P4").</summary>
    public string NextId()
    {
        var highest = 0;

        foreach (var profile in Profiles)
        {
            if (profile.Id.Length > 1 && int.TryParse(profile.Id[1..], out var number))
                highest = Math.Max(highest, number);
        }

        return "P" + (highest + 1);
    }

    /// <summary>
    /// Repairs a loaded file and migrates the old fixed M-state layout. Release builds pass
    /// <paramref name="enforceFixedOsd"/> to force Video/3 s; Debug keeps a deliberately changed
    /// OSD source and duration so they can be tested from the UI.
    /// </summary>
    public void Normalize(bool enforceFixedOsd = false)
    {
        Profiles ??= [];

        if (Version < 2)
        {
            // v1 stored the four M-key combinations as profiles. The keyboard only ever reports
            // one M-key, so those entries could never be selected; drop them, keep the real ones.
            Profiles.RemoveAll(p => p is null || p.Id is "M12" or "M13" or "M23" or "M123");
        }

        Profiles = Profiles.Where(p => p is not null).ToList();

        if (Profiles.Count == 0)
            Profiles.AddRange(CreateDefault().Profiles);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var profile in Profiles)
        {
            if (string.IsNullOrWhiteSpace(profile.Id) || !seen.Add(profile.Id))
            {
                profile.Id = NextId();
                seen.Add(profile.Id);
            }

            if (string.IsNullOrWhiteSpace(profile.Name))
                profile.Name = profile.Id;

            profile.Backlight = NormalizeHex(profile.Backlight);
            profile.Brightness = Math.Clamp(profile.Brightness, 0, 100);
            profile.KeyBrightness = Math.Clamp(profile.KeyBrightness, 0, 100);
            profile.Actions ??= [];
            profile.MacroBindings ??= [];

            foreach (var binding in profile.MacroBindings.ToList())
            {
                if (string.IsNullOrWhiteSpace(binding.Key) || binding.Value is null)
                    profile.MacroBindings.Remove(binding.Key);
                else
                    binding.Value.Normalize();
            }
        }

        if (Find(ActiveId) is null)
            ActiveId = Profiles[0].Id;

        if (string.IsNullOrWhiteSpace(LastPageKey))
            LastPageKey = null;
        else
            LastPageKey = LastPageKey.Trim();

        Language = NormalizeLanguage(Language);

        Led ??= new LedAnimationSettings();
        Led.Normalize();

        if (enforceFixedOsd)
        {
            // Release only: a saved "Windows"/"Both"/2.2 s choice must not survive a restart.
            OsdVolumeSource = LcdMediaOverlay.DefaultSource;
            OsdDurationMs = (int)LcdMediaOverlay.DefaultDuration.TotalMilliseconds;
        }
        else
        {
            // Debug: keep an explicitly selected source, but reject corrupt values and clamp the
            // lifetime to the overlay's supported range.
            if (!Enum.IsDefined(OsdVolumeSource))
                OsdVolumeSource = LcdMediaOverlay.DefaultSource;
            OsdDurationMs = Math.Clamp(OsdDurationMs,
                (int)LcdMediaOverlay.MinDuration.TotalMilliseconds,
                (int)LcdMediaOverlay.MaxDuration.TotalMilliseconds);
        }

        Version = CurrentVersion;
    }

    /// <summary>Accepts "de"/"de-DE" and "en"/"en-US"; anything else becomes German.</summary>
    private static string NormalizeLanguage(string? value)
    {
        var text = (value ?? string.Empty).Trim().ToLowerInvariant();
        return text.StartsWith("en", StringComparison.Ordinal) ? "en" : "de";
    }

    /// <summary>Returns a valid "RRGGBB" string, falling back to the default colour.</summary>
    public static string NormalizeHex(string? value)
    {
        if (value is null)
            return "7E0015";

        var hex = value.Trim().TrimStart('#');
        if (hex.Length != 6 || !hex.All(Uri.IsHexDigit))
            return "7E0015";

        return hex.ToUpperInvariant();
    }
}
