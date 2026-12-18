using System.Text.Json;

namespace CKGitBridge;

public static class SicknastyConfig
{
    private static readonly string[] DefaultProtectedRoots =
    [
        @"D:\SICKnasty Suite",
        @"D:\xEdit 4.1.5q",
        @"F:\Claude\backup\Private Account Files",
        @"D:\Claude\_lightbox"
    ];

    private static readonly Lazy<LoadedConfig> Cached = new(Load);

    public static IReadOnlyList<string> ProtectedReadOnlyPaths => Cached.Value.ProtectedReadOnlyPaths;

    public static string OutputRoot => Cached.Value.OutputRoot;

    public static bool IsProtectedPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var full = Normalize(path);
        foreach (var root in ProtectedReadOnlyPaths)
        {
            var normalizedRoot = Normalize(root);
            if (full.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase) ||
                full.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public static string? GetProtectedRootMatch(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var full = Normalize(path);
        foreach (var root in ProtectedReadOnlyPaths)
        {
            var normalizedRoot = Normalize(root);
            if (full.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase) ||
                full.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return root;
            }
        }
        return null;
    }

    public static string? GetEnvOverride(string key)
    {
        if (Cached.Value.EnvOverrides.TryGetValue(key, out var envName) && !string.IsNullOrWhiteSpace(envName))
        {
            var val = Environment.GetEnvironmentVariable(envName);
            if (!string.IsNullOrWhiteSpace(val)) return val.Trim();
        }
        return null;
    }

    private static LoadedConfig Load()
    {
        var file = FindConfigFile();
        if (file is null)
            return new LoadedConfig(DefaultProtectedRoots, @"F:\Claude\Claude outputs", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var root = doc.RootElement;
            var protectedPaths = new List<string>(DefaultProtectedRoots);
            if (root.TryGetProperty("protected_read_only_paths", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        var val = item.GetString();
                        if (!string.IsNullOrWhiteSpace(val) &&
                            !protectedPaths.Any(x => x.Equals(val, StringComparison.OrdinalIgnoreCase)))
                        {
                            protectedPaths.Add(val);
                        }
                    }
                }
            }

            var outputRoot = @"F:\Claude\Claude outputs";
            if (root.TryGetProperty("output_root", out var outEl) && outEl.ValueKind == JsonValueKind.String)
            {
                var val = outEl.GetString();
                if (!string.IsNullOrWhiteSpace(val)) outputRoot = val;
            }

            var envOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty("env_overrides", out var envEl) && envEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in envEl.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.String)
                    {
                        var val = prop.Value.GetString();
                        if (!string.IsNullOrWhiteSpace(val)) envOverrides[prop.Name] = val;
                    }
                }
            }

            return new LoadedConfig(protectedPaths, outputRoot, envOverrides);
        }
        catch
        {
            return new LoadedConfig(DefaultProtectedRoots, @"F:\Claude\Claude outputs", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        }
    }

    private static string? FindConfigFile()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            var dir = new DirectoryInfo(start);
            for (var depth = 0; depth < 4 && dir is not null; depth++, dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "sicknasty-fo4.config.json");
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }

    private static string Normalize(string path) =>
        Path.GetFullPath(path.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private sealed record LoadedConfig(
        IReadOnlyList<string> ProtectedReadOnlyPaths,
        string OutputRoot,
        IReadOnlyDictionary<string, string> EnvOverrides);
}
