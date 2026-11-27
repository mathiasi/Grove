using Grove.Core.Catalog;
using Grove.Core.Config;
using Grove.Core.Git;

namespace Grove.Core.Tests.Catalog;

public class CatalogScannerTests : IDisposable
{
    private static readonly string[] DefaultSkip = ["bin", "obj", "node_modules", ".git", ".vs", "packages"];

    private readonly GitSandbox _git = new();

    public void Dispose()
    {
        _git.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// catalog\foo                      main checkout (depth 3)
    /// catalog\foo\.claude\worktrees\x  nested linked worktree (level 3 from foo; depth restarts there)
    /// catalog\foo-wt\y                 sibling linked worktree inside the catalog
    /// elsewhere\foo-outside            linked worktree outside the catalog
    /// catalog\plain                    no git
    /// scripts                          second entry: *.ps1, depth 1
    /// </summary>
    private void BuildStandardLayout()
    {
        _git.InitRepo(
            @"catalog\foo",
            @"src\Foo.sln",
            @"src\deeper\Mid.slnx",
            @"deep\a\b\c\TooDeep.sln",
            @"bin\Debug\Skipped.sln",
            @"tools\run.ps1");
        _git.Git(@"catalog\foo", "worktree", "add", "-q", @".claude\worktrees\x", "-b", "claude/x");
        _git.Git(@"catalog\foo", "worktree", "add", "-q", @"..\foo-wt\y", "-b", "feature-y");
        _git.Git(@"catalog\foo", "worktree", "add", "-q", @"..\..\elsewhere\foo-outside", "-b", "outside");

        _git.File(@"catalog\plain\Plain.sln");
        _git.File(@"catalog\plain\node_modules\pkg\Bad.sln");
        _git.File(@"catalog\plain\notes.txt");

        _git.File(@"scripts\a.ps1");
        _git.File(@"scripts\sub\b.ps1");
        _git.File(@"scripts\sub\deeper\c.ps1");
        _git.File(@"scripts\readme.sln");
    }

    private static ScanResult Scan(params CatalogEntry[] entries) =>
        new CatalogScanner(new GitClassifier(), DefaultSkip).Scan(entries, TestContext.Current.CancellationToken);

    private CatalogEntry Entry(string relativePath, string patterns, int depth, FolderResults folders = FolderResults.None, params string[] exclude) =>
        new()
        {
            Path = _git.Path(relativePath),
            Patterns = patterns,
            Depth = depth,
            Folders = folders,
            Exclude = exclude.Select(e => _git.Path(e)).ToList(),
        };

    private string[] Files(ScanResult result) =>
        result.Items.Where(i => i.Kind == ItemKind.File)
            .Select(i => Path.GetRelativePath(_git.Root, i.Path))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    [Fact]
    public void Two_entries_apply_their_own_patterns_and_depths()
    {
        BuildStandardLayout();

        var result = Scan(Entry("catalog", "*.sln;*.slnx", 3), Entry("scripts", "*.ps1", 1));

        Assert.Equal(
            new[]
            {
                @"catalog\foo-wt\y\src\deeper\Mid.slnx",
                @"catalog\foo-wt\y\src\Foo.sln",
                @"catalog\foo\.claude\worktrees\x\src\deeper\Mid.slnx",
                @"catalog\foo\.claude\worktrees\x\src\Foo.sln",
                @"catalog\foo\src\deeper\Mid.slnx",
                @"catalog\foo\src\Foo.sln",
                @"catalog\plain\Plain.sln",
                @"elsewhere\foo-outside\src\deeper\Mid.slnx",
                @"elsewhere\foo-outside\src\Foo.sln",
                @"scripts\a.ps1",
                @"scripts\sub\b.ps1",
            }.Order(StringComparer.OrdinalIgnoreCase),
            Files(result));
    }

    [Fact]
    public void Skipped_folder_names_are_never_entered()
    {
        BuildStandardLayout();

        var files = Files(Scan(Entry("catalog", "*.sln", 10)));

        Assert.DoesNotContain(files, f => f.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(files, f => f.Contains(@"\node_modules\", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(@"catalog\foo\deep\a\b\c\TooDeep.sln", files);
    }

    [Fact]
    public void Depth_restarts_at_a_nested_worktree_root()
    {
        _git.InitRepo("repo", @"one\two\Two.sln");
        _git.Git("repo", "worktree", "add", "-q", @".claude\worktrees\wt", "-b", "wt");

        // From repo: .claude(1)\worktrees(2)\wt(3) — the worktree root is just within depth 3, and
        // one\two\Two.sln is at level 2 from it (level 5 from repo).
        var files = Files(Scan(Entry("repo", "*.sln", 3)));

        Assert.Contains(@"repo\.claude\worktrees\wt\one\two\Two.sln", files);
        Assert.Contains(@"repo\one\two\Two.sln", files);
    }

    [Fact]
    public void Worktree_beyond_the_depth_limit_is_still_found_through_the_worktree_list()
    {
        _git.InitRepo("repo", @"Top.sln");
        _git.Git("repo", "worktree", "add", "-q", @"very\deep\nest\of\worktrees\wt", "-b", "wt");

        var files = Files(Scan(Entry("repo", "*.sln", 1)));

        Assert.Contains(@"repo\very\deep\nest\of\worktrees\wt\Top.sln", files);
    }

    [Fact]
    public void Items_remember_their_worktree_root()
    {
        BuildStandardLayout();

        var result = Scan(Entry("catalog", "*.sln", 3));
        string? RootOf(string relative) =>
            result.Items.Single(i => PathUtil.Comparer.Equals(i.Path, _git.Path(relative))).WorktreeRoot;

        Assert.Equal(_git.Path(@"catalog\foo"), RootOf(@"catalog\foo\src\Foo.sln"));
        Assert.Equal(_git.Path(@"catalog\foo\.claude\worktrees\x"), RootOf(@"catalog\foo\.claude\worktrees\x\src\Foo.sln"));
        Assert.Equal(_git.Path(@"elsewhere\foo-outside"), RootOf(@"elsewhere\foo-outside\src\Foo.sln"));
        Assert.Null(RootOf(@"catalog\plain\Plain.sln"));
        Assert.Equal(4, result.Roots.Count);
    }

    [Fact]
    public void Repo_roots_appear_as_folder_results()
    {
        BuildStandardLayout();

        var folders = Scan(Entry("catalog", "*.sln", 3, FolderResults.RepoRoots))
            .Items.Where(i => i.Kind == ItemKind.Folder)
            .Select(i => Path.GetRelativePath(_git.Root, i.Path))
            .Order(StringComparer.OrdinalIgnoreCase);

        Assert.Equal(
            new[] { @"catalog\foo", @"catalog\foo-wt\y", @"catalog\foo\.claude\worktrees\x", @"elsewhere\foo-outside" }
                .Order(StringComparer.OrdinalIgnoreCase),
            folders);
    }

    [Fact]
    public void All_folders_mode_lists_every_folder_walked()
    {
        _git.File(@"tree\a\b\file.txt");

        var folders = Scan(Entry("tree", "*.none", 5, FolderResults.All))
            .Items.Where(i => i.Kind == ItemKind.Folder)
            .Select(i => Path.GetRelativePath(_git.Root, i.Path))
            .Order(StringComparer.OrdinalIgnoreCase);

        Assert.Equal([@"tree\a", @"tree\a\b"], folders);
    }

    [Fact]
    public void Excluded_paths_are_left_out_even_when_reached_through_the_worktree_list()
    {
        BuildStandardLayout();

        var files = Files(Scan(Entry("catalog", "*.sln", 3, FolderResults.None, @"catalog\foo-wt", @"elsewhere")));

        Assert.DoesNotContain(files, f => f.StartsWith(@"catalog\foo-wt", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(files, f => f.StartsWith("elsewhere", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(@"catalog\foo\src\Foo.sln", files);
    }

    [Fact]
    public void Overlapping_entries_report_each_file_once()
    {
        BuildStandardLayout();

        var result = Scan(Entry("catalog", "*.sln", 3), Entry(@"catalog\foo", "*.sln", 3));

        var paths = result.Items.Select(i => i.Path).ToList();
        Assert.Equal(paths.Count, paths.Distinct(PathUtil.Comparer).Count());
        Assert.All(result.Items, i => Assert.Equal(0, i.EntryIndex));
    }

    [Fact]
    public void Bare_repo_worktree_in_catalog_brings_in_its_sibling_outside()
    {
        _git.InitRepo("origin", "App.sln");
        _git.Git(string.Empty, "clone", "-q", "--bare", "origin", "bare.git");
        _git.Git("bare.git", "worktree", "add", "-q", @"..\catalog\app-main", "main");
        _git.Git("bare.git", "worktree", "add", "-q", @"..\outside\app-feat", "-b", "feat");

        var files = Files(Scan(Entry("catalog", "*.sln", 2)));

        Assert.Equal([@"catalog\app-main\App.sln", @"outside\app-feat\App.sln"], files);
    }

    [Fact]
    public void Submodule_files_belong_to_the_submodule_root()
    {
        _git.InitRepo("lib", "Lib.sln");
        _git.InitRepo(@"catalog\parent", "Parent.sln");
        _git.Git(@"catalog\parent", "submodule", "add", "-q", _git.Path("lib"), "libs/lib");
        _git.Git(@"catalog\parent", "commit", "-q", "-m", "add submodule");

        var result = Scan(Entry("catalog", "*.sln", 4));

        var lib = result.Items.Single(i => i.Path.EndsWith("Lib.sln", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(_git.Path(@"catalog\parent\libs\lib"), lib.WorktreeRoot);
        Assert.Contains(result.Items, i => i.Path.EndsWith("Parent.sln", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Missing_catalog_folder_is_reported_not_thrown()
    {
        var result = Scan(Entry("does-not-exist", "*.sln", 3));

        Assert.Empty(result.Items);
        Assert.Equal([_git.Path("does-not-exist")], result.MissingPaths);
    }

    [Fact]
    public void ScanWorktree_rewalks_a_single_worktree()
    {
        BuildStandardLayout();
        var entry = Entry("catalog", "*.sln", 3);

        var result = new CatalogScanner(new GitClassifier(), DefaultSkip).ScanWorktree(_git.Path(@"catalog\foo-wt\y"), entry, 0, TestContext.Current.CancellationToken);

        Assert.Equal([@"catalog\foo-wt\y\src\Foo.sln"], Files(result));
    }
}
