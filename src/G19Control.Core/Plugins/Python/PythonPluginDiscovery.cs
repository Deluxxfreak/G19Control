namespace G19Control.Core.Plugins.Python;

/// <summary>Finds Python LCD pages in the same folder as the C# plugin DLLs.</summary>
public static class PythonPluginDiscovery
{
    public static IReadOnlyList<PythonPluginManifest> Discover(string folder, List<string>? errors)
    {
        try
        {
            PythonPluginInfrastructure.EnsureHelper();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errors?.Add($"Python-Helper: {ex.Message}");
            return [];
        }

        string[] scripts;
        try
        {
            scripts = Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*.py").OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray()
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errors?.Add($"Python-Plugins: {ex.Message}");
            return [];
        }

        var manifests = new List<PythonPluginManifest>();
        foreach (var script in scripts)
        {
            var manifest = PythonPluginManifest.TryLoad(script, out var error);
            if (manifest is null)
            {
                errors?.Add($"{Path.GetFileName(script)}: {error}");
                continue;
            }

            manifests.Add(manifest);
        }

        return manifests;
    }
}
