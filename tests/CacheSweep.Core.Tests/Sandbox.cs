using System.Diagnostics;

namespace CacheSweep.Core.Tests;

/// <summary>A throwaway folder under the temp directory. Everything the tests touch lives here.</summary>
public sealed class Sandbox : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("cachesweep-test-").FullName;

    private readonly List<string> _junctions = [];

    public string PathOf(string relative) => Path.Combine(Root, relative);

    public string Directory_(string relative) => Directory.CreateDirectory(PathOf(relative)).FullName;

    public string File_(string relative, int bytes = 1, int ageDays = 0)
    {
        var path = PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        if (ageDays > 0)
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-ageDays));
        return path;
    }

    /// <summary>Junctions are reparse points that can be created without Administrator rights.</summary>
    public string Junction(string relative, string target)
    {
        var link = PathOf(relative);
        var start = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            CreateNoWindow = true,
            RedirectStandardOutput = true
        };
        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        _junctions.Add(link);
        return link;
    }

    public void Dispose()
    {
        // Junctions are removed first, non-recursively, so nothing is ever deleted through them.
        foreach (var link in _junctions)
            Directory.Delete(link);

        Directory.Delete(Root, recursive: true);
    }
}
