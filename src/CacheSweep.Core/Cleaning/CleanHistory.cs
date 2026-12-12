using System.Globalization;
using System.Text.RegularExpressions;

namespace CacheSweep.Core.Cleaning;

public enum HistoryKind
{
    Clean,
    OldProject,
    MoveToRecycleBin,
}

/// <param name="Bytes">Bytes removed (or, for a move, the size of the folder).</param>
/// <param name="Success">False for a cancelled run or a folder that could not be moved.</param>
public sealed record HistoryEntry(
    DateTimeOffset Time, HistoryKind Kind, string Target, long Files, long Bytes, bool Success)
{
    /// <summary>What counts towards "bytes freed": a folder that was not moved freed nothing.</summary>
    public long FreedBytes => Kind == HistoryKind.MoveToRecycleBin && !Success ? 0 : Bytes;
}

public sealed record HistoryTotals(long ThisMonthBytes, long AllTimeBytes);

/// <summary>
/// Reads the plain-text logs written by <see cref="CleanLog"/>. Lines that do not match the format are
/// skipped, so a damaged or hand-edited log never stops the rest from being read.
/// </summary>
public static partial class CleanHistory
{
    private const string TimeFormat = "yyyy-MM-dd HH:mm:ss zzz";
    private const string OldProjectPrefix = "old-project ";

    [GeneratedRegex(@"^(?<time>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d [+-]\d\d:\d\d) cleanup (?<state>finished|cancelled): ")]
    private static partial Regex RunHeader();

    [GeneratedRegex(@"^  (?<id>\S.*) \((?<action>\w+)\): (?<files>\d+) files, (?<bytes>\d+) bytes, \d+ skipped$")]
    private static partial Regex RuleLine();

    [GeneratedRegex(@"^(?<time>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d [+-]\d\d:\d\d) report folder (?<state>moved to Recycle Bin|not moved): (?<path>.+) \((?<files>\d+) files, (?<bytes>\d+) bytes\)$")]
    private static partial Regex MoveLine();

    /// <summary>Entries of every <c>cachesweep-*.log</c> in the folder, newest first. A missing folder gives none.</summary>
    public static IReadOnlyList<HistoryEntry> Read(string directory)
    {
        if (!Directory.Exists(directory))
            return [];

        var entries = new List<HistoryEntry>();
        foreach (var file in Directory.EnumerateFiles(directory, "cachesweep-*.log"))
        {
            try
            {
                entries.AddRange(Parse(File.ReadLines(file)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A log that cannot be read is left out of the history.
            }
        }

        return entries.OrderByDescending(e => e.Time).ToList();
    }

    public static IReadOnlyList<HistoryEntry> Parse(IEnumerable<string> lines)
    {
        var entries = new List<HistoryEntry>();
        DateTimeOffset? runTime = null;
        var runSuccess = false;

        foreach (var line in lines)
        {
            var header = RunHeader().Match(line);
            if (header.Success)
            {
                runTime = TryTime(header.Groups["time"].Value);
                runSuccess = header.Groups["state"].Value == "finished";
                continue;
            }

            var move = MoveLine().Match(line);
            if (move.Success)
            {
                runTime = null;
                if (TryTime(move.Groups["time"].Value) is { } moveTime
                    && TryNumber(move.Groups["files"].Value) is { } files
                    && TryNumber(move.Groups["bytes"].Value) is { } bytes)
                {
                    entries.Add(new HistoryEntry(moveTime, HistoryKind.MoveToRecycleBin, move.Groups["path"].Value,
                        files, bytes, move.Groups["state"].Value != "not moved"));
                }

                continue;
            }

            var rule = RuleLine().Match(line);
            if (rule.Success && runTime is { } time
                && TryNumber(rule.Groups["files"].Value) is { } ruleFiles
                && TryNumber(rule.Groups["bytes"].Value) is { } ruleBytes)
            {
                var id = rule.Groups["id"].Value;
                var oldProject = id.StartsWith(OldProjectPrefix, StringComparison.Ordinal);
                entries.Add(new HistoryEntry(time,
                    oldProject ? HistoryKind.OldProject : HistoryKind.Clean,
                    oldProject ? id[OldProjectPrefix.Length..] : id,
                    ruleFiles, ruleBytes, runSuccess));
            }
        }

        return entries;
    }

    /// <summary>Bytes freed in the calendar month of <paramref name="now"/> (in its own offset) and in all.</summary>
    public static HistoryTotals Totals(IEnumerable<HistoryEntry> entries, DateTimeOffset now)
    {
        long month = 0, all = 0;
        foreach (var entry in entries)
        {
            all += entry.FreedBytes;
            var local = entry.Time.ToOffset(now.Offset);
            if (local.Year == now.Year && local.Month == now.Month)
                month += entry.FreedBytes;
        }

        return new HistoryTotals(month, all);
    }

    private static DateTimeOffset? TryTime(string text) =>
        DateTimeOffset.TryParseExact(text, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time
            : null;

    private static long? TryNumber(string text) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;
}
