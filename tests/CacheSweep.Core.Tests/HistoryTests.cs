using CacheSweep.Core.Cleaning;
using CacheSweep.Core.Rules;

namespace CacheSweep.Core.Tests;

public class HistoryTests
{
    private static readonly DateTimeOffset Time = new(2026, 12, 12, 8, 48, 57, TimeSpan.FromHours(7));

    [Fact]
    public void Round_trips_what_CleanLog_writes()
    {
        using var sandbox = new Sandbox();
        var report = new CleanReport([
            new RuleCleanResult { Rule = new CleanupRule { Id = "user-temp", Action = CleanAction.Delete }, RemovedFiles = 5, RemovedBytes = 1000, SkippedCount = 2,
                Skipped = [new SkippedItem(@"C:\x", "locked")] },
            new RuleCleanResult { Rule = new CleanupRule { Id = @"old-project D:\p\bin", Action = CleanAction.RecycleBin }, RemovedFiles = 3, RemovedBytes = 500 },
        ], Cancelled: false);
        CleanLog.Write(report, sandbox.Root, Time);
        CleanLog.WriteMove(@"C:\Users\a\Big (1)", 9, 4000, true, sandbox.Root, Time.AddMinutes(1));
        CleanLog.WriteMove(@"C:\Users\a\Other", 1, 70, false, sandbox.Root, Time.AddMinutes(2));

        var entries = CleanHistory.Read(sandbox.Root);

        Assert.Equal(4, entries.Count);
        Assert.Equal(HistoryKind.MoveToRecycleBin, entries[0].Kind);
        Assert.False(entries[0].Success);
        Assert.Equal(0, entries[0].FreedBytes);
        Assert.Equal(@"C:\Users\a\Big (1)", entries[1].Target);
        Assert.Equal(4000, entries[1].FreedBytes);
        var project = entries.Single(e => e.Kind == HistoryKind.OldProject);
        Assert.Equal(@"D:\p\bin", project.Target);
        Assert.Equal(500, project.Bytes);
        var clean = entries.Single(e => e.Kind == HistoryKind.Clean);
        Assert.Equal(("user-temp", 5L, 1000L, true), (clean.Target, clean.Files, clean.Bytes, clean.Success));
        Assert.Equal(Time, clean.Time);
    }

    [Fact]
    public void Cancelled_run_is_not_a_success()
    {
        var lines = new[]
        {
            "2026-12-10 21:57:47 +07:00 cleanup cancelled: 1 files, 10 bytes removed, 0 skipped",
            "  npm-cache (Delete): 1 files, 10 bytes, 0 skipped",
        };
        Assert.False(CleanHistory.Parse(lines).Single().Success);
    }

    [Fact]
    public void Malformed_lines_are_skipped_and_do_not_leak_into_the_next_run()
    {
        var lines = new[]
        {
            "  orphan (Delete): 1 files, 10 bytes, 0 skipped",          // no header yet
            "garbage",
            "2026-13-45 99:99:99 +07:00 cleanup finished: x",            // bad date: header ignored
            "  after-bad (Delete): 1 files, 10 bytes, 0 skipped",
            "2026-12-10 21:57:47 +07:00 cleanup finished: 1 files",
            "  good (Delete): 2 files, 20 bytes, 0 skipped",
            "  bad-numbers (Delete): many files, 20 bytes, 0 skipped",
            "    skipped C:\\x - denied",
            "    ... and 5 more",
            "  big (Delete): 1 files, 99999999999999999999999 bytes, 0 skipped", // overflow
            "2026-12-10 22:00:00 +07:00 report folder moved to Recycle Bin: C:\\a (x files, 1 bytes)",
            "",
        };

        var entries = CleanHistory.Parse(lines);

        Assert.Equal("good", Assert.Single(entries).Target);
    }

    [Fact]
    public void Totals_split_this_month_from_all_time()
    {
        var now = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.FromHours(7));
        HistoryEntry E(DateTimeOffset t, long b, bool ok = true) => new(t, HistoryKind.Clean, "x", 1, b, ok);

        var totals = CleanHistory.Totals([
            E(now.AddDays(-1), 100),
            E(now.AddMonths(-1), 1000),
            E(now.AddYears(-1), 10000),
            new HistoryEntry(now, HistoryKind.MoveToRecycleBin, "y", 1, 5000, false),
        ], now);

        Assert.Equal(100, totals.ThisMonthBytes);
        Assert.Equal(11100, totals.AllTimeBytes);
    }

    [Fact]
    public void Missing_folder_and_unrelated_files_give_nothing()
    {
        using var sandbox = new Sandbox();
        sandbox.File_("notes.txt");
        Assert.Empty(CleanHistory.Read(sandbox.Root));
        Assert.Empty(CleanHistory.Read(sandbox.PathOf("nope")));
    }
}
