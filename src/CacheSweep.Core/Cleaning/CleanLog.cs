using System.Globalization;
using System.Text;

namespace CacheSweep.Core.Cleaning;

/// <summary>Appends one block per cleanup run to a daily log file.</summary>
public static class CleanLog
{
    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "CacheSweep", "logs");

    /// <summary>One folder the user moved to the Recycle Bin from the report.</summary>
    public static void WriteMove(
        string folder, long files, long bytes, bool moved, string directory, DateTimeOffset time)
    {
        var culture = CultureInfo.InvariantCulture;
        Directory.CreateDirectory(directory);
        File.AppendAllText(Path.Combine(directory, $"cachesweep-{time.ToString("yyyy-MM-dd", culture)}.log"),
            string.Create(culture,
                $"{time:yyyy-MM-dd HH:mm:ss zzz} report folder {(moved ? "moved to Recycle Bin" : "not moved")}: {folder} ({files} files, {bytes} bytes){Environment.NewLine}"));
    }

    /// <returns>The path of the log file.</returns>
    public static string Write(CleanReport report, string directory, DateTimeOffset time)
    {
        var culture = CultureInfo.InvariantCulture;
        var text = new StringBuilder();
        var stamp = time.ToString("yyyy-MM-dd HH:mm:ss zzz", culture);

        text.AppendLine(culture, $"{stamp} cleanup {(report.Cancelled ? "cancelled" : "finished")}: " +
            $"{report.RemovedFiles} files, {report.RemovedBytes} bytes removed, {report.SkippedCount} skipped");

        foreach (var rule in report.Rules)
        {
            text.AppendLine(culture, $"  {rule.Rule.Id} ({rule.Rule.Action}): {rule.RemovedFiles} files, " +
                $"{rule.RemovedBytes} bytes, {rule.SkippedCount} skipped");

            foreach (var item in rule.Skipped)
                text.AppendLine(culture, $"    skipped {item.Path} - {item.Reason}");

            if (rule.SkippedCount > rule.Skipped.Count)
                text.AppendLine(culture, $"    ... and {rule.SkippedCount - rule.Skipped.Count} more");
        }

        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"cachesweep-{time.ToString("yyyy-MM-dd", culture)}.log");
        File.AppendAllText(path, text.ToString());
        return path;
    }
}
