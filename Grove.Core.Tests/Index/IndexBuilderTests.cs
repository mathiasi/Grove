using Grove.Core.Catalog;
using Grove.Core.Config;
using Grove.Core.Git;
using Grove.Core.Index;
using Grove.Core.VisualStudio;

namespace Grove.Core.Tests.Index;

public class IndexBuilderTests : IDisposable
{
    private readonly GitSandbox _git = new();

    public void Dispose()
    {
        _git.Dispose();
        GC.SuppressFinalize(this);
    }

    private GroveConfig Config(string patterns = "*.sln", int depth = 4) => new()
    {
        Catalog = [new CatalogEntry { Path = _git.Path("catalog"), Patterns = patterns, Depth = depth, Folders = FolderResults.None }],
        SkipFolderNames = ["bin", "obj", ".git"],
    };

    private static IEnumerable<string> Names(IndexSnapshot snapshot) =>
        snapshot.Items.Select(i => i.Path);

    [Fact]
    public void Full_build_classifies_every_item_and_stamps_every_worktree()
    {
        _git.InitRepo(@"catalog\foo", "Foo.sln");
        _git.Git(@"catalog\foo", "worktree", "add", "-q", @"..\..\outside\foo-x", "-b", "feature-x");
        _git.File(@"catalog\plain\Plain.sln");

        var snapshot = new IndexBuilder(Config()).BuildFull(TestContext.Current.CancellationToken);

        Assert.Equal(3, snapshot.Items.Count);
        var outside = snapshot.Items.Single(i => i.Path == _git.Path(@"outside\foo-x\Foo.sln"));
        Assert.Equal("feature-x", snapshot.LocationOf(outside)!.Branch);
        Assert.Null(snapshot.LocationOf(snapshot.Items.Single(i => i.Path.EndsWith("Plain.sln", StringComparison.Ordinal))));
        Assert.Equal(2, snapshot.Worktrees.Count);
        Assert.All(snapshot.Worktrees, w => Assert.NotEqual(DateTime.MinValue, w.HeadUtc));
        Assert.Contains(snapshot.Folders, f => f.CommonDir is null && f.Path == _git.Path("catalog"));
        Assert.Contains(snapshot.Folders, f => f.CommonDir is not null);
        Assert.False(snapshot.IsEmpty);
    }

    [Fact]
    public void Visual_studio_recent_solutions_bring_their_worktree_siblings()
    {
        _git.InitRepo(@"catalog\inside", "Inside.sln");
        _git.InitRepo(@"elsewhere\app", @"src\App.sln");
        _git.Git(@"elsewhere\app", "worktree", "add", "-q", @"..\app-wt\feat", "-b", "feat");
        IReadOnlyList<VsRecentItem> recent =
        [
            new(_git.Path(@"elsewhere\app\src\App.sln"), DateTime.UtcNow, false),
            new(_git.Path(@"catalog\inside\Inside.sln"), DateTime.UtcNow, false),
            new(_git.Path(@"gone\Gone.sln"), DateTime.UtcNow, false),
        ];

        var snapshot = new IndexBuilder(Config(), () => recent).BuildFull(TestContext.Current.CancellationToken);

        var app = snapshot.Items.Single(i => i.Path == _git.Path(@"elsewhere\app\src\App.sln"));
        var sibling = snapshot.Items.Single(i => i.Path == _git.Path(@"elsewhere\app-wt\feat\src\App.sln"));
        Assert.Equal(ItemSource.VisualStudioRecent, app.Source);
        Assert.Equal(ItemSource.VisualStudioRecent, sibling.Source);
        Assert.Equal("feat", snapshot.LocationOf(sibling)!.Branch);
        Assert.Equal(ItemSource.Catalog, snapshot.Items.Single(i => i.Path.EndsWith("Inside.sln", StringComparison.Ordinal)).Source);
        Assert.DoesNotContain(snapshot.Items, i => i.Path.EndsWith("Gone.sln", StringComparison.Ordinal));
    }

    [Fact]
    public void Unchanged_disk_reports_no_changes()
    {
        _git.InitRepo(@"catalog\foo", "Foo.sln");
        var snapshot = new IndexBuilder(Config()).BuildFull(TestContext.Current.CancellationToken);

        Assert.False(FreshnessChecker.Check(snapshot).HasChanges);
    }

    [Fact]
    public void New_worktree_is_picked_up_without_a_full_scan()
    {
        _git.InitRepo(@"catalog\foo", "Foo.sln");
        var builder = new IndexBuilder(Config());
        var before = builder.BuildFull(TestContext.Current.CancellationToken);

        _git.Git(@"catalog\foo", "worktree", "add", "-q", @"..\..\far\away", "-b", "far");
        var report = FreshnessChecker.Check(before);
        var after = builder.Update(before, report, TestContext.Current.CancellationToken);

        Assert.False(report.NeedsFullRebuild);
        Assert.Equal([(_git.Path(@"far\away"), 0)], report.Added);
        Assert.Contains(_git.Path(@"far\away\Foo.sln"), Names(after));
        Assert.False(FreshnessChecker.Check(after).HasChanges);
    }

    [Fact]
    public void Removed_worktree_drops_its_items()
    {
        _git.InitRepo(@"catalog\foo", "Foo.sln");
        _git.Git(@"catalog\foo", "worktree", "add", "-q", @"..\foo-x", "-b", "x");
        var builder = new IndexBuilder(Config());
        var before = builder.BuildFull(TestContext.Current.CancellationToken);
        Assert.Contains(_git.Path(@"catalog\foo-x\Foo.sln"), Names(before));

        _git.Git(@"catalog\foo", "worktree", "remove", @"..\foo-x");
        var after = builder.Update(before, FreshnessChecker.Check(before), TestContext.Current.CancellationToken);

        Assert.DoesNotContain(_git.Path(@"catalog\foo-x\Foo.sln"), Names(after));
        Assert.DoesNotContain(after.Locations.Keys, r => r.EndsWith("foo-x", StringComparison.Ordinal));
    }

    [Fact]
    public void Branch_switch_updates_the_location()
    {
        _git.InitRepo(@"catalog\foo", "Foo.sln");
        var builder = new IndexBuilder(Config());
        var before = builder.BuildFull(TestContext.Current.CancellationToken);

        _git.Git(@"catalog\foo", "checkout", "-q", "-b", "renamed-branch");
        var report = FreshnessChecker.Check(before);
        var after = builder.Update(before, report, TestContext.Current.CancellationToken);

        Assert.Contains(_git.Path(@"catalog\foo"), report.HeadChanged);
        Assert.Equal("renamed-branch", after.Locations[_git.Path(@"catalog\foo")].Branch);
    }

    [Fact]
    public void Git_index_change_rescans_just_that_worktree()
    {
        _git.InitRepo(@"catalog\foo", "Foo.sln");
        var builder = new IndexBuilder(Config());
        var before = builder.BuildFull(TestContext.Current.CancellationToken);

        _git.File(@"catalog\foo\tools\New.sln");
        _git.Git(@"catalog\foo", "add", "-A");
        var report = FreshnessChecker.Check(before);
        var after = builder.Update(before, report, TestContext.Current.CancellationToken);

        Assert.Equal([_git.Path(@"catalog\foo")], report.ContentChanged);
        Assert.Contains(_git.Path(@"catalog\foo\tools\New.sln"), Names(after));
    }

    [Fact]
    public void New_folder_in_a_catalog_root_triggers_a_full_rebuild()
    {
        _git.InitRepo(@"catalog\foo", "Foo.sln");
        var builder = new IndexBuilder(Config());
        var before = builder.BuildFull(TestContext.Current.CancellationToken);

        _git.InitRepo(@"catalog\newclone", "New.sln");
        var report = FreshnessChecker.Check(before);
        var after = builder.Update(before, report, TestContext.Current.CancellationToken);

        Assert.True(report.NeedsFullRebuild);
        Assert.Contains(_git.Path(@"catalog\newclone\New.sln"), Names(after));
    }

    [Fact]
    public void Changed_config_forces_a_full_rebuild()
    {
        _git.InitRepo(@"catalog\foo", "Foo.sln", "Foo.slnx");
        var before = new IndexBuilder(Config("*.sln")).BuildFull(TestContext.Current.CancellationToken);
        Assert.Single(before.Items);

        var after = new IndexBuilder(Config("*.sln;*.slnx")).Update(before, new FreshnessReport(), TestContext.Current.CancellationToken);

        Assert.Equal(2, after.Items.Count);
        Assert.NotEqual(before.ConfigFingerprint, after.ConfigFingerprint);
    }

    [Fact]
    public void Fingerprint_ignores_skip_name_order_and_case()
    {
        var a = new GroveConfig { Catalog = [new CatalogEntry { Path = @"D:\src", Patterns = "*.sln", Depth = 10 }], SkipFolderNames = ["bin", "OBJ"] };
        var b = new GroveConfig { Catalog = [new CatalogEntry { Path = @"d:\SRC", Patterns = "*.SLN", Depth = 10 }], SkipFolderNames = ["obj", "bin"] };

        Assert.Equal(IndexBuilder.ComputeFingerprint(a, true), IndexBuilder.ComputeFingerprint(b, true));
        Assert.NotEqual(IndexBuilder.ComputeFingerprint(a, true), IndexBuilder.ComputeFingerprint(a, false));
    }

    [Fact]
    public void Linked_worktree_found_only_via_list_keeps_the_entry_patterns()
    {
        _git.InitRepo(@"catalog\foo", "Foo.sln", "Foo.slnx");
        _git.Git(@"catalog\foo", "worktree", "add", "-q", @"..\..\outside\wt", "-b", "wt");

        var snapshot = new IndexBuilder(Config("*.slnx")).BuildFull(TestContext.Current.CancellationToken);

        Assert.Equal(
            new[] { _git.Path(@"catalog\foo\Foo.slnx"), _git.Path(@"outside\wt\Foo.slnx") }.Order(PathUtil.Comparer),
            Names(snapshot).Order(PathUtil.Comparer));
        Assert.All(snapshot.Worktrees, w => Assert.Equal(0, w.EntryIndex));
        Assert.Equal(ItemKind.File, Assert.Single(snapshot.Items, i => i.Path.Contains("outside", StringComparison.Ordinal)).Kind);
        Assert.Equal(WorktreeKind.Linked, snapshot.Locations[_git.Path(@"outside\wt")].Kind);
    }
}
