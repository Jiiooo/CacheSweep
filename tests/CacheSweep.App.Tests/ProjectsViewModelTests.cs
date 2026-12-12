using CacheSweep.App.ViewModels;
using CacheSweep.Core.Cleaning;

namespace CacheSweep.App.Tests;

public sealed class ProjectsViewModelTests : LanguageTest
{
    private readonly Sandbox _box = new();
    private readonly FakeDialogs _dialogs = new();

    private string Logs => _box.PathOf("logs");

    private ProjectsViewModel Create() => new MainViewModel(
        _dialogs, Rules.Of(), new FakeRecycleBin(), Logs, _box.PathOf("settings.json"), _box.PathOf("models")).Projects;

    public override void Dispose()
    {
        base.Dispose();
        _box.Dispose();
    }

    private string OldProject()
    {
        var root = _box.Directory_("code");
        _box.File_("code/app/app.csproj", 10, ageDays: 90);
        _box.File_("code/app/Program.cs", 10, ageDays: 90);
        _box.File_("code/app/obj/x.dll", 5000, ageDays: 90);
        return root;
    }

    [Fact]
    public void Search_needs_a_folder_and_a_valid_age()
    {
        var model = Create();
        Assert.False(model.SearchCommand.CanExecute(null)); // no folder yet

        model.Roots.Add(_box.Root);
        Assert.True(model.SearchCommand.CanExecute(null)); // the default age

        foreach (var invalid in new[] { "0", "-5", "abc", "", " ", "1.5", "36501", "99999999999" })
        {
            model.MinAgeDays = invalid;
            Assert.False(model.SearchCommand.CanExecute(null), $"'{invalid}' must be rejected");
        }

        foreach (var valid in new[] { "1", "30", "36500" })
        {
            model.MinAgeDays = valid;
            Assert.True(model.SearchCommand.CanExecute(null), $"'{valid}' must be accepted");
        }
    }

    [Fact]
    public void Picking_folders_adds_each_once_and_a_dismissed_dialog_adds_none()
    {
        var model = Create();
        var folder = _box.Directory_("a");

        _dialogs.Picked = null;
        model.AddRootCommand.Execute(null);
        Assert.Empty(model.Roots);

        _dialogs.Picked = [folder, folder.ToUpperInvariant()];
        model.AddRootCommand.Execute(null);
        model.AddRootCommand.Execute(null);
        Assert.Single(model.Roots);
    }

    [Fact]
    public void Removing_a_root_needs_a_selection()
    {
        var model = Create();
        model.Roots.Add(_box.Root);
        Assert.False(model.RemoveRootCommand.CanExecute(null));

        model.SelectedRoot = _box.Root;
        Assert.True(model.RemoveRootCommand.CanExecute(null));

        model.RemoveRootCommand.Execute(null);
        Assert.Empty(model.Roots);
        Assert.False(model.SearchCommand.CanExecute(null));
    }

    [Fact]
    public void Move_waits_for_a_ticked_result_and_changing_the_age_forgets_results() => PumpContext.Run(async () =>
    {
        var model = Create();
        model.Roots.Add(OldProject());

        await model.SearchCommand.ExecuteAsync(null);

        var item = Assert.Single(model.Items);
        Assert.False(model.MoveCommand.CanExecute(null)); // nothing is ticked for the user
        Assert.True(model.SelectAllCommand.CanExecute(null));

        item.IsSelected = true;
        Assert.True(model.MoveCommand.CanExecute(null));

        model.MinAgeDays = "60";
        Assert.Empty(model.Items);
        Assert.False(model.MoveCommand.CanExecute(null));
    });

    [Fact]
    public void While_searching_the_model_is_busy_and_cannot_move() => PumpContext.Run(async () =>
    {
        var model = Create();
        model.Roots.Add(OldProject());

        var search = model.SearchCommand.ExecuteAsync(null);

        Assert.True(model.IsSearching);
        Assert.True(model.IsBusy);
        Assert.False(model.AddRootCommand.CanExecute(null));
        Assert.False(model.MoveCommand.CanExecute(null));

        await search;

        Assert.True(model.IsIdle);
        Assert.True(model.AddRootCommand.CanExecute(null));
    });

    [Fact]
    public void Moving_asks_first_then_moves_and_logs_an_old_project() => PumpContext.Run(async () =>
    {
        var model = Create();
        var root = OldProject();
        var obj = Path.Combine(root, "app", "obj");
        model.Roots.Add(root);
        await model.SearchCommand.ExecuteAsync(null);
        model.SelectAllCommand.Execute(null);

        _dialogs.Answer = false;
        await model.MoveCommand.ExecuteAsync(null);
        Assert.True(Directory.Exists(obj));
        Assert.False(Directory.Exists(Logs));

        _dialogs.Answer = true;
        var move = model.MoveCommand.ExecuteAsync(null);
        Assert.True(model.IsMoving);
        Assert.False(model.SearchCommand.CanExecute(null));
        await move;

        Assert.False(Directory.Exists(obj));
        Assert.False(model.IsMoving);
        var entry = Assert.Single(CleanHistory.Read(Logs));
        Assert.Equal(HistoryKind.OldProject, entry.Kind);
        Assert.Equal(obj, entry.Target);
    });
}
