namespace CacheSweep.Core.Platform;

/// <summary>
/// Turns a rule path (environment variables plus "*" wildcards, one folder level each) into the
/// existing files and folders it refers to. Anything reached through a reparse point is dropped.
/// </summary>
public sealed class PathExpander(IFileSystem fileSystem, Func<string, string?>? variables = null)
{
    private readonly Func<string, string?> _variables = variables ?? SystemVariable;

    private static string? SystemVariable(string name) =>
        name.Equals(SteamLocation.Variable, StringComparison.OrdinalIgnoreCase)
            ? SteamLocation.Find()
            : Environment.GetEnvironmentVariable(name);

    public IReadOnlyList<string> Expand(string rulePath)
    {
        var expanded = ExpandVariables(rulePath);
        if (expanded is null || !Path.IsPathFullyQualified(expanded))
            return [];

        var root = Path.GetPathRoot(expanded)!;
        var segments = expanded[root.Length..].Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);

        // A drive root alone is never a target, and ".." could walk out of the rule path.
        if (segments.Length == 0 || root.Contains('*') || segments.Any(s => s is "." or ".." || s.Contains("**")))
            return [];

        var current = new List<string> { root };
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            var isLast = i == segments.Length - 1;
            var next = new List<string>();

            foreach (var parent in current)
            {
                if (segment.Contains('*'))
                {
                    next.AddRange(Match(parent, segment)
                        .Where(e => isLast || e is DirectoryInfo)
                        .Select(e => e.FullName));
                }
                else
                {
                    var path = Path.Combine(parent, segment);
                    var entry = fileSystem.GetEntry(path);
                    if (entry is not null && !IsReparsePoint(entry) && (isLast || entry is DirectoryInfo))
                        next.Add(path);
                }
            }

            current = next;
        }

        return current.Select(Path.GetFullPath).ToList();
    }

    private static bool IsReparsePoint(FileSystemInfo entry)
    {
        // Locked system files such as pagefile.sys report attributes of -1 when they cannot be read.
        var attributes = entry.Attributes;
        return (int)attributes != -1 && attributes.HasFlag(FileAttributes.ReparsePoint);
    }

    private IReadOnlyList<FileSystemInfo> Match(string parent, string pattern)
    {
        try
        {
            return fileSystem.Enumerate(parent, pattern).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private string? ExpandVariables(string path)
    {
        var parts = path.Split('%');
        if (parts.Length % 2 == 0)
            return null;

        for (var i = 1; i < parts.Length; i += 2)
        {
            var value = _variables(parts[i]);
            if (string.IsNullOrEmpty(value))
                return null;

            parts[i] = value;
        }

        return string.Concat(parts);
    }
}
