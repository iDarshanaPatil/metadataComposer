using Microsoft.Extensions.Configuration.Memory;

namespace MetadataComposer.Configuration;

public static class DotEnv
{
    /// <summary>
    /// Adds the nearest <c>.env</c> (searching upward from the working directory) as the
    /// lowest-priority configuration source, so real environment variables still win.
    /// </summary>
    public static void AddDotEnv(this IConfigurationBuilder configuration)
    {
        var path = Find(Directory.GetCurrentDirectory());
        if (path is null) return;
        var values = Parse(File.ReadAllLines(path));
        configuration.Sources.Insert(0, new MemoryConfigurationSource { InitialData = values });
    }

    private static string? Find(string directory)
    {
        for (var dir = new DirectoryInfo(directory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, ".env");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    internal static Dictionary<string, string?> Parse(IEnumerable<string> lines)
    {
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith("export ")) line = line["export ".Length..].TrimStart();
            var separator = line.IndexOf('=');
            if (separator <= 0) continue;
            var value = line[(separator + 1)..].Trim();
            if (value.Length >= 2 && (value[0] is '"' or '\'') && value[^1] == value[0])
                value = value[1..^1];
            values[line[..separator].Trim()] = value;
        }
        return values;
    }
}
