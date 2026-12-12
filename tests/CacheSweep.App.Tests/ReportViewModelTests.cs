using CacheSweep.App.ViewModels;
using CacheSweep.Core.Cleaning;
using CacheSweep.Core.Exploring;
using CacheSweep.Core.Platform;
using CacheSweep.Core.Reporting;
using CacheSweep.Core.Rules;
using CacheSweep.Core.Scanning;

namespace CacheSweep.App.Tests;

public sealed class ReportViewModelTests : LanguageTest
{
    private const long MinBytes = 1000;

    private readonly Sandbox _box = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeRecycleBin _bin = new();

    private string Profile => _box.PathOf("profile");
    private string Logs => _box.PathOf("logs");

    public override void Dispose()
    {
        base.Dispose();
        _box.Dispose();
    }

    // A user profile with four rule folders, two big folders no rule covers (one of them sensitive) and a small one.
    private ReportViewModel Create(Func<bool>? otherRemoval = null)
    {
        _box.File_("profile/rules/safe/a.tmp", 3000);
        _box.File_("profile/rules/caution/b.tmp", 2000);
        _box.File_("profile/rules/review/c.bin", 1500);
        _box.File_("profile/rules/info/d.bin", 400);
        _box.File_("profile/BigData/e.bin", 6000);
        _box.File_("profile/.ssh/key", 5000);
        _box.File_("profile/Small/f.bin", 100);

        var fileSystem = new PhysicalFileSystem();
        var expander = new PathExpander(fileSystem);
        var guard = new PathGuard(new ProtectedFolders());
        var rules = new[]
        {
            Rules.Make("safe-rule", _box.PathOf("profile/rules/safe"), Safety.Safe),
            Rules.Make("caution-rule", _box.PathOf("profile/rules/caution"), Safety.Caution),
            Rules.Make("review-rule", _box.PathOf("profile/rules/review"), Safety.ReviewOnly),
            Rules.Make("info-rule", _box.PathOf("profile/rules/info"), Safety.Info),
        };

        return new ReportViewModel(
            new Scanner(fileSystem, expander, _bin), new FolderExplorer(fileSystem), expander, guard, rules,
            new AiViewModel(_box.PathOf("models")), new FolderRemover(fileSystem, _bin, guard, Profile),
            otherRemoval ?? (() => false), _dialogs, Logs, Profile, MinBytes);
    }

    [Fact]
    public void Nothing_is_shown_until_the_report_is_created()
    {
        var model = Create();

        Assert.False(model.HasReport);
        Assert.Empty(model.Suggested);
        Assert.Empty(model.Consider);
        Assert.Empty(model.Unknown);
    }

    [Fact]
    public void The_report_sorts_rules_and_folders_into_three_lists() => PumpContext.Run(async () =>
    {
        var model = Create();

        await model.CreateCommand.ExecuteAsync(null);

        Assert.True(model.HasReport);
        Assert.Equal(["safe-rule"], model.Suggested.Select(l => l.Name));
        Assert.Equal(["caution-rule", "review-rule"], model.Consider.Select(l => l.Name)); // by size, Info left out
        Assert.Equal(["BigData", ".ssh"], model.Unknown.Select(r => r.Name));
        Assert.Contains("3", model.SuggestedTitle);
    });

    [Fact]
    public void Only_a_row_that_passes_the_checks_can_be_moved() => PumpContext.Run(async () =>
    {
        var model = Create();
        await model.CreateCommand.ExecuteAsync(null);

        var big = model.Unknown.Single(r => r.Name == "BigData");
        var ssh = model.Unknown.Single(r => r.Name == ".ssh");

        Assert.True(model.MoveCommand.CanExecute(big));
        Assert.False(model.MoveCommand.CanExecute(ssh));
        Assert.Equal(FolderBlock.Sensitive, ssh.Block);
        Assert.False(model.MoveCommand.CanExecute(null));
    });

    [Fact]
    public void While_the_report_runs_it_is_busy_and_moving_is_blocked() => PumpContext.Run(async () =>
    {
        var model = Create();
        await model.CreateCommand.ExecuteAsync(null);
        var big = model.Unknown.Single(r => r.Name == "BigData");

        var again = model.CreateCommand.ExecuteAsync(null);

        Assert.True(model.IsRunning);
        Assert.False(model.CreateCommand.CanExecute(null));
        Assert.False(model.HasReport);
        Assert.Empty(model.Unknown);

        await again;

        Assert.False(model.IsRunning);
        Assert.True(model.CreateCommand.CanExecute(null));
        Assert.True(model.MoveCommand.CanExecute(model.Unknown.Single(r => r.Name == "BigData")));
        Assert.NotNull(big);
    });

    [Fact]
    public void Declining_the_confirmation_keeps_the_folder() => PumpContext.Run(async () =>
    {
        var model = Create();
        await model.CreateCommand.ExecuteAsync(null);
        var big = model.Unknown.Single(r => r.Name == "BigData");
        _dialogs.Answer = false;

        await model.MoveCommand.ExecuteAsync(big);

        Assert.Contains(big.Path, Assert.Single(_dialogs.Questions));
        Assert.True(Directory.Exists(big.Path));
        Assert.Empty(_bin.Moved);
        Assert.Contains(big, model.Unknown);
        Assert.False(model.IsMoving);
    });

    [Fact]
    public void Confirming_moves_the_folder_off_the_list_and_logs_it() => PumpContext.Run(async () =>
    {
        var model = Create();
        await model.CreateCommand.ExecuteAsync(null);
        var big = model.Unknown.Single(r => r.Name == "BigData");
        _dialogs.Answer = true;

        await model.MoveCommand.ExecuteAsync(big);

        Assert.Equal([big.Path], _bin.Moved);
        Assert.DoesNotContain(big, model.Unknown);
        var entry = Assert.Single(CleanHistory.Read(Logs));
        Assert.Equal((HistoryKind.MoveToRecycleBin, big.Path, true), (entry.Kind, entry.Target, entry.Success));
    });

    [Fact]
    public void Moving_waits_while_a_cleanup_is_running() => PumpContext.Run(async () =>
    {
        var model = Create(otherRemoval: () => true);
        await model.CreateCommand.ExecuteAsync(null);
        var big = model.Unknown.Single(r => r.Name == "BigData");
        _dialogs.Answer = true;

        await model.MoveCommand.ExecuteAsync(big);

        Assert.Empty(_dialogs.Questions);
        Assert.Empty(_bin.Moved);
        Assert.True(Directory.Exists(big.Path));
    });
}
