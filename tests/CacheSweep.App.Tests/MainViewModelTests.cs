using CacheSweep.App.Localization;
using CacheSweep.App.ViewModels;
using CacheSweep.Core;
using CacheSweep.Core.Cleaning;
using CacheSweep.Core.Rules;

namespace CacheSweep.App.Tests;

public sealed class MainViewModelTests : LanguageTest
{
    private readonly Sandbox _box = new();
    private readonly FakeDialogs _dialogs = new();

    private string Logs => _box.PathOf("logs");

    private MainViewModel Create(params CleanupRule[] rules) => new(
        _dialogs, Rules.Of(rules), new FakeRecycleBin(), Logs, _box.PathOf("settings.json"), _box.PathOf("models"));

    private (MainViewModel Model, string Safe, string Caution) CreateWithFiles()
    {
        var safe = _box.Directory_("safe");
        var caution = _box.Directory_("caution");
        _box.File_("safe/a.tmp", 3000);
        _box.File_("caution/b.tmp", 2000);
        _box.File_("review/c.bin", 1000);
        return (Create(
            Rules.Make("safe-rule", safe, Safety.Safe),
            Rules.Make("caution-rule", caution, Safety.Caution),
            Rules.Make("review-rule", _box.PathOf("review"), Safety.ReviewOnly)), safe, caution);
    }

    public override void Dispose()
    {
        base.Dispose();
        _box.Dispose();
    }

    [Fact]
    public void Clean_cannot_run_before_anything_is_scanned()
    {
        var (model, _, _) = CreateWithFiles();

        Assert.False(model.CleanCommand.CanExecute(null));
        Assert.True(model.ScanCommand.CanExecute(null));
        Assert.True(model.IsIdle);
    }

    [Fact]
    public void After_a_scan_only_safe_items_are_ticked_and_clean_can_run() => PumpContext.Run(async () =>
    {
        var (model, _, _) = CreateWithFiles();

        await model.ScanCommand.ExecuteAsync(null);

        Assert.Equal(3, model.Items.Count);
        Assert.Equal(["safe-rule"], model.Items.Where(i => i.IsSelected).Select(i => i.Rule.Id));
        Assert.True(model.CleanCommand.CanExecute(null));

        var review = model.Items.Single(i => i.Rule.Id == "review-rule");
        Assert.False(review.CanSelect);
    });

    [Fact]
    public void Unticking_everything_disables_clean_and_ticking_a_caution_item_enables_it() => PumpContext.Run(async () =>
    {
        var (model, _, _) = CreateWithFiles();
        await model.ScanCommand.ExecuteAsync(null);

        model.Items.Single(i => i.Rule.Id == "safe-rule").IsSelected = false;
        Assert.False(model.CleanCommand.CanExecute(null));

        model.Items.Single(i => i.Rule.Id == "caution-rule").IsSelected = true;
        Assert.True(model.CleanCommand.CanExecute(null));
    });

    [Fact]
    public void While_scanning_the_model_is_busy_and_cleaning_is_blocked() => PumpContext.Run(async () =>
    {
        var (model, _, _) = CreateWithFiles();
        await model.ScanCommand.ExecuteAsync(null);

        var scan = model.ScanCommand.ExecuteAsync(null);

        Assert.True(model.IsScanning);
        Assert.True(model.IsBusy);
        Assert.False(model.IsIdle);
        Assert.False(model.CleanCommand.CanExecute(null));
        Assert.False(model.RestartAsAdminCommand.CanExecute(null));

        await scan;

        Assert.True(model.IsIdle);
        Assert.True(model.CleanCommand.CanExecute(null));
    });

    [Fact]
    public void While_cleaning_scanning_and_a_second_clean_are_blocked() => PumpContext.Run(async () =>
    {
        var (model, _, _) = CreateWithFiles();
        await model.ScanCommand.ExecuteAsync(null);
        _dialogs.Answer = true;

        var clean = model.CleanCommand.ExecuteAsync(null);

        Assert.True(model.IsCleaning);
        Assert.False(model.ScanCommand.CanExecute(null));
        Assert.False(model.CleanCommand.CanExecute(null));
        Assert.False(model.RestartAsAdminCommand.CanExecute(null));

        await clean;

        Assert.False(model.IsCleaning);
        Assert.True(model.IsIdle);
    });

    [Fact]
    public void Declining_the_confirmation_changes_nothing() => PumpContext.Run(async () =>
    {
        var (model, safe, _) = CreateWithFiles();
        await model.ScanCommand.ExecuteAsync(null);
        _dialogs.Answer = false;

        await model.CleanCommand.ExecuteAsync(null);

        var question = Assert.Single(_dialogs.Questions);
        Assert.Contains("safe-rule", question);
        Assert.True(File.Exists(Path.Combine(safe, "a.tmp")));
        Assert.False(Directory.Exists(Logs));
        Assert.False(model.IsCleaning);
    });

    [Fact]
    public void Confirming_removes_only_the_ticked_item_and_logs_it() => PumpContext.Run(async () =>
    {
        var (model, safe, caution) = CreateWithFiles();
        await model.ScanCommand.ExecuteAsync(null);
        _dialogs.Answer = true;

        await model.CleanCommand.ExecuteAsync(null);

        Assert.False(File.Exists(Path.Combine(safe, "a.tmp")));
        Assert.True(File.Exists(Path.Combine(caution, "b.tmp")));
        Assert.NotNull(model.Summary);

        var entry = Assert.Single(CleanHistory.Read(Logs));
        Assert.Equal(("safe-rule", 3000L, true), (entry.Target, entry.Bytes, entry.Success));

        model.History.Refresh();
        Assert.Single(model.History.Rows);
        Assert.False(model.History.IsEmpty);
    });

    [Fact]
    public void Switching_language_rewords_the_screen_and_remembers_the_choice()
    {
        var (model, _, _) = CreateWithFiles();
        Assert.Equal(AppLanguage.English, Text.Language);
        var english = model.Status;

        model.SwitchLanguageCommand.Execute(null);

        Assert.Equal(AppLanguage.Indonesian, Text.Language);
        Assert.NotEqual(english, model.Status);
        Assert.Equal(AppLanguage.Indonesian, AppSettings.Load(_box.PathOf("settings.json")).Language);

        model.SwitchLanguageCommand.Execute(null);

        Assert.Equal(AppLanguage.English, Text.Language);
        Assert.Equal(english, model.Status);
        Assert.Equal(AppLanguage.English, AppSettings.Load(_box.PathOf("settings.json")).Language);
    }

    [Fact]
    public void Switching_language_keeps_the_scan_results_and_rewords_the_history() => PumpContext.Run(async () =>
    {
        var (model, _, _) = CreateWithFiles();
        await model.ScanCommand.ExecuteAsync(null);
        CleanLog.WriteMove(@"C:\x\y", 1, 10, true, Logs, DateTimeOffset.Now);
        model.History.Refresh();
        var action = model.History.Rows.Single().Action;

        model.SwitchLanguageCommand.Execute(null);

        Assert.Equal(3, model.Items.Count);
        Assert.Single(model.History.Rows);
        Assert.Equal(action, model.History.Rows.Single().Action); // "Recycle Bin" in both languages
        Assert.StartsWith("Bulan ini", model.History.MonthText);
    });
}
