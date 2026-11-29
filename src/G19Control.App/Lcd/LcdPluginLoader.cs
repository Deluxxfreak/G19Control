using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Text.Json;
using G19Control.Core.Plugins;
using G19Control.Core.Plugins.Python;
using G19Control.LcdSdk;
using G19Control.App.Localization;

namespace G19Control.App.Lcd;

/// <summary>A plugin DLL that was loaded successfully.</summary>
/// <param name="Host">The host services for this plugin, or null for a title-only listing.</param>
/// <param name="LoadContext">The private load context, or null for Python pages.</param>
internal sealed record LcdPluginEntry(
    string Title, string FilePath, ILcdPlugin Instance,
    PluginHostContext? Host = null, AssemblyLoadContext? LoadContext = null);

/// <summary>Optional <c>plugin.json</c> beside a managed plugin assembly.</summary>
/// <param name="Assembly">File name of the managed entry assembly inside the plugin folder.</param>
/// <param name="Type">Optional full type name implementing <see cref="ILcdPlugin"/>.</param>
/// <param name="Title">Optional page title override.</param>
internal sealed record PluginManifest(string? Assembly, string? Type, string? Title);

/// <summary>
/// Loads one plugin per folder below <c>%APPDATA%\G19Control\plugins</c>. Native DLLs are never
/// plugin candidates; managed assemblies get a collectible load context that resolves their
/// managed and native dependencies from the same folder. Python scripts stay in the root folder.
/// </summary>
internal static class LcdPluginLoader
{
    private const string ManifestFile = "plugin.json";

    private static readonly JsonSerializerOptions ManifestJson = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "G19Control", "plugins");

    /// <param name="errors">Diagnostic messages from discovery, construction and initialization.</param>
    /// <param name="runtime">
    /// Host services. Pass <see langword="null"/> only for a title-only listing (plugin editor).
    /// </param>
    public static IReadOnlyList<LcdPluginEntry> Load(
        List<string>? errors = null, PluginRuntime? runtime = null)
    {
        var entries = new List<LcdPluginEntry>();

        string[] directories;
        try
        {
            directories = Directory.Exists(Folder)
                ? Directory.GetDirectories(Folder).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray()
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errors?.Add(UiLanguage.TFormat($"Plugin-Ordner: {ex.Message}"));
            return entries;
        }

        foreach (var directory in directories)
            entries.AddRange(LoadFolder(directory, errors, runtime));

        // Python pages need no C# per plugin: discovery turns each *.py plus optional *.py.json
        // into the same LcdPluginEntry the DLL loader produces.
        foreach (var manifest in PythonPluginDiscovery.Discover(Folder, errors))
        {
            try
            {
                var plugin = new PythonPluginAdapter(manifest, runtime);
                var host = runtime?.CreateHost(
                    plugin,
                    typeof(PythonPluginAdapter),
                    manifest.ScriptPath,
                    PluginDataStore.StableId("python", Path.GetFileName(manifest.ScriptPath)));
                entries.Add(new LcdPluginEntry(manifest.Title, manifest.ScriptPath, plugin, host));
            }
            catch (Exception ex)
            {
                errors?.Add(UiLanguage.TFormat($"{Path.GetFileName(manifest.ScriptPath)}: {ex.Message}"));
            }
        }

        return entries;
    }

    private static IReadOnlyList<LcdPluginEntry> LoadFolder(
        string directory, List<string>? errors, PluginRuntime? runtime)
    {
        var result = new List<LcdPluginEntry>();
        var manifest = ReadManifest(directory, errors);

        var managed = Directory.GetFiles(directory, "*.dll", SearchOption.TopDirectoryOnly)
            .Where(IsManagedAssembly)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (manifest?.Assembly is { Length: > 0 } configured)
        {
            var simple = Path.GetFileName(configured);
            if (!string.Equals(simple, configured, StringComparison.OrdinalIgnoreCase)
                || configured.Contains("..", StringComparison.Ordinal))
            {
                errors?.Add(UiLanguage.TFormat($"{Path.GetFileName(directory)}/{ManifestFile}: Assembly muss eine Datei im Pluginordner sein"));
                return result;
            }

            var entryPath = Path.Combine(directory, simple);
            if (!File.Exists(entryPath))
            {
                errors?.Add(UiLanguage.TFormat($"{Path.GetFileName(directory)}/{ManifestFile}: {simple} nicht gefunden"));
                return result;
            }
            if (!IsManagedAssembly(entryPath))
            {
                errors?.Add(UiLanguage.TFormat($"{Path.GetFileName(directory)}/{simple}: keine verwaltete Assembly"));
                return result;
            }
            managed = [entryPath];
        }
        else if (managed.Length == 0)
        {
            // A folder with only native DLLs is a dependency folder, not a plugin.
            return result;
        }

        PluginLoadContext? context = null;
        var wantedType = manifest?.Type?.Trim();
        var produced = false;

        foreach (var file in managed)
        {
            try
            {
                context ??= new PluginLoadContext(directory, file);
                var assembly = context.LoadFromAssemblyPath(Path.GetFullPath(file));

                foreach (var type in SafeTypes(assembly))
                {
                    if (!type.IsClass || type.IsAbstract || !type.IsPublic)
                        continue;
                    if (!typeof(ILcdPlugin).IsAssignableFrom(type))
                        continue;
                    if (!string.IsNullOrEmpty(wantedType)
                        && !string.Equals(type.FullName, wantedType, StringComparison.OrdinalIgnoreCase))
                        continue;

#if !DEBUG
                    // Undocumented diagnostic marker: debug-only plugins stay out of Release.
                    if (type.IsDefined(typeof(PluginDebugOnlyAttribute), inherit: false))
                        continue;
#endif

                    if (type.GetConstructor(Type.EmptyTypes) is null)
                    {
                        errors?.Add(UiLanguage.TFormat($"{Path.GetFileName(file)}: {type.FullName}: Konstruktor ohne Parameter fehlt"));
                        continue;
                    }
                    if (Activator.CreateInstance(type) is not ILcdPlugin plugin)
                        continue;

                    var title = string.IsNullOrWhiteSpace(manifest?.Title)
                        ? plugin.Title
                        : manifest!.Title!;
                    if (string.IsNullOrWhiteSpace(title))
                        title = type.Name;

                    var host = runtime?.CreateHost(plugin, type, file);
                    result.Add(new LcdPluginEntry(title, file, plugin, host, context));
                    produced = true;
                }
            }
            // A plugin controls property getters such as Title and static initializers. Catch every
            // managed exception here so a single bad DLL cannot abort app start, the editor or the
            // headless --plugins run. Fatal process exceptions cannot be caught by managed code.
            catch (Exception ex)
            {
                errors?.Add(UiLanguage.TFormat($"{Path.GetFileName(file)}: {ex.Message}"));
            }
        }

        if (!produced)
        {
            if (!string.IsNullOrEmpty(wantedType))
                errors?.Add(UiLanguage.TFormat($"{Path.GetFileName(directory)}: Typ {wantedType} nicht gefunden"));
            context?.Unload();
        }

        return result;
    }

    private static PluginManifest? ReadManifest(string directory, List<string>? errors)
    {
        var path = Path.Combine(directory, ManifestFile);
        if (!File.Exists(path))
            return null;

        try
        {
            return JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(path), ManifestJson);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            errors?.Add(UiLanguage.TFormat($"{Path.GetFileName(directory)}/{ManifestFile}: {ex.Message}"));
            return null;
        }
    }

    /// <summary>Native DLLs have no CLR header and must never reach the plugin loader.</summary>
    private static bool IsManagedAssembly(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var pe = new PEReader(stream);
            return pe.HasMetadata && pe.PEHeaders.CorHeader is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or BadImageFormatException or InvalidOperationException)
        {
            return false;
        }
    }

    private static IEnumerable<Type> SafeTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>();
        }
    }

    /// <summary>Releases the private load contexts after their plugin pages have been removed.</summary>
    public static void Unload(IEnumerable<LcdPluginEntry> entries)
    {
        foreach (var context in entries.Select(entry => entry.LoadContext)
                     .OfType<AssemblyLoadContext>().Distinct())
        {
            try
            {
                context.Unload();
            }
            catch (InvalidOperationException)
            {
                // Already unloaded; nothing else to do.
            }
        }
    }

    /// <summary>Creates the folder so the editor and docs can point at it.</summary>
    public static void EnsureFolder()
    {
        try
        {
            Directory.CreateDirectory(Folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The app still works without plugins; the error shows up in the status line.
        }
    }

    /// <summary>
    /// One collectible context per plugin folder. Host assemblies stay shared with the default
    /// context so the plugin sees the same ILcdPlugin type the host does; everything else resolves
    /// from that plugin folder, including native dependencies.
    /// </summary>
    private sealed class PluginLoadContext : AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver _resolver;
        private readonly string _folder;

        public PluginLoadContext(string folder, string mainAssembly)
            : base($"G19Control:{Path.GetFileName(folder)}:{Path.GetFileNameWithoutExtension(mainAssembly)}",
                isCollectible: true)
        {
            _folder = Path.GetFullPath(folder);
            _resolver = new AssemblyDependencyResolver(Path.GetFullPath(mainAssembly));
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (string.IsNullOrEmpty(assemblyName.Name))
                return null;

            // Sharing the API is mandatory: a private LcdSdk copy would create a different
            // ILcdPlugin type identity and the host would never see the plugin.
            if (assemblyName.Name.StartsWith("G19Control.", StringComparison.OrdinalIgnoreCase))
                return null;

            var resolved = _resolver.ResolveAssemblyToPath(assemblyName);
            if (resolved is not null)
                return LoadFromAssemblyPath(resolved);

            var local = Path.Combine(_folder, assemblyName.Name + ".dll");
            return File.Exists(local) ? LoadFromAssemblyPath(local) : null;
        }

        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
        {
            var resolved = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
            if (resolved is not null)
                return LoadUnmanagedDllFromPath(resolved);

            var file = Path.GetFileName(unmanagedDllName);
            var bare = Path.GetFileNameWithoutExtension(file);
            foreach (var candidate in new[]
                     {
                         file, file + ".dll", bare + ".dll",
                         "lib" + bare, "lib" + bare + ".dll",
                     })
            {
                var local = Path.Combine(_folder, candidate);
                if (File.Exists(local))
                    return LoadUnmanagedDllFromPath(local);
            }

            return IntPtr.Zero;
        }
    }
}
