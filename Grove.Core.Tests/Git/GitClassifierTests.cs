using Grove.Core.Git;

namespace Grove.Core.Tests.Git;

public class GitClassifierTests : IDisposable
{
    private readonly GitSandbox _git = new();
    private readonly GitClassifier _classifier = new();

    public void Dispose()
    {
        _git.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void Main_checkout_reports_repo_branch_and_main()
    {
        var repo = _git.InitRepo(@"catalog\foo", @"src\Foo.sln");

        var location = Assert.IsType<GitLocation>(_classifier.Classify(_git.Path(@"catalog\foo\src")));

        Assert.Equal(repo, location.WorktreeRoot);
        Assert.Equal("foo", location.RepoName);
        Assert.Equal("foo", location.WorktreeName);
        Assert.Equal(WorktreeKind.Main, location.Kind);
        Assert.Equal("main", location.Branch);
        Assert.False(location.IsDetached);
        Assert.False(location.IsSubmodule);
        Assert.Equal(Path.Combine(repo, ".git"), location.CommonDir);
    }

    [Fact]
    public void Linked_worktree_shares_repo_name_and_common_dir_with_main()
    {
        _git.InitRepo(@"catalog\foo", @"src\Foo.sln");
        _git.Git(@"catalog\foo", "worktree", "add", "-q", @"..\foo-wt\feature-x", "-b", "feature-x");

        var main = _classifier.Classify(_git.Path(@"catalog\foo\src"))!;
        var linked = _classifier.Classify(_git.Path(@"catalog\foo-wt\feature-x\src"))!;

        Assert.Equal(WorktreeKind.Linked, linked.Kind);
        Assert.Equal("foo", linked.RepoName);
        Assert.Equal("feature-x", linked.WorktreeName);
        Assert.Equal("feature-x", linked.Branch);
        Assert.Equal(main.CommonDir, linked.CommonDir);
        Assert.NotEqual(main.GitDir, linked.GitDir);
    }

    [Fact]
    public void Worktree_nested_inside_main_checkout_is_classified_by_nearest_dot_git()
    {
        _git.InitRepo("foo", @"src\Foo.sln");
        _git.Git("foo", "worktree", "add", "-q", @".claude\worktrees\brave-turing-1a2b3c", "-b", "claude/brave-turing-1a2b3c");

        var nested = _classifier.Classify(_git.Path(@"foo\.claude\worktrees\brave-turing-1a2b3c\src"))!;
        var main = _classifier.Classify(_git.Path(@"foo\src"))!;

        Assert.Equal(WorktreeKind.Linked, nested.Kind);
        Assert.Equal("brave-turing-1a2b3c", nested.WorktreeName);
        Assert.Equal("claude/brave-turing-1a2b3c", nested.Branch);
        Assert.Equal("foo", nested.RepoName);
        Assert.Equal(WorktreeKind.Main, main.Kind);
    }

    [Fact]
    public void Detached_head_reports_short_sha()
    {
        _git.InitRepo("foo");
        _git.Git("foo", "worktree", "add", "-q", "--detach", @"..\det");
        var sha = _git.Git("foo", "rev-parse", "--short=7", "HEAD");

        var location = _classifier.Classify(_git.Path("det"))!;

        Assert.True(location.IsDetached);
        Assert.Null(location.Branch);
        Assert.Equal(sha, location.DetachedSha);
        Assert.Equal($"detached @ {sha}", location.BranchDisplay);
    }

    [Fact]
    public void Bare_repo_worktree_on_head_branch_counts_as_main()
    {
        _git.InitRepo("origin");
        _git.Git(string.Empty, "clone", "-q", "--bare", "origin", "bare.git");
        _git.Git("bare.git", "worktree", "add", "-q", @"..\bare-wt\main", "main");
        _git.Git("bare.git", "worktree", "add", "-q", @"..\bare-wt\feat", "-b", "feat");

        var main = _classifier.Classify(_git.Path(@"bare-wt\main"))!;
        var feat = _classifier.Classify(_git.Path(@"bare-wt\feat"))!;

        Assert.Equal("bare", main.RepoName);
        Assert.Equal(WorktreeKind.Main, main.Kind);
        Assert.Equal("bare", feat.RepoName);
        Assert.Equal(WorktreeKind.Linked, feat.Kind);
        Assert.Equal("feat", feat.Branch);
    }

    [Fact]
    public void Dot_bare_layout_names_repo_after_its_folder()
    {
        _git.InitRepo("origin");
        _git.Git(string.Empty, "clone", "-q", "--bare", "origin", @"proj\.bare");
        _git.File(@"proj\.git", "gitdir: ./.bare\n");
        _git.Git("proj", "worktree", "add", "-q", "main", "main");
        _git.Git("proj", "worktree", "add", "-q", "topic", "-b", "topic");

        var main = _classifier.Classify(_git.Path(@"proj\main"))!;
        var topic = _classifier.Classify(_git.Path(@"proj\topic"))!;

        Assert.Equal("proj", main.RepoName);
        Assert.Equal(WorktreeKind.Main, main.Kind);
        Assert.Equal("proj", topic.RepoName);
        Assert.Equal(WorktreeKind.Linked, topic.Kind);
    }

    [Fact]
    public void Submodule_reports_its_own_repo_and_names_the_parent()
    {
        _git.InitRepo("lib", "lib.txt");
        _git.InitRepo("parent");
        _git.Git("parent", "submodule", "add", "-q", _git.Path("lib"), @"libs/lib");
        _git.Git("parent", "commit", "-q", "-m", "add submodule");

        var sub = _classifier.Classify(_git.Path(@"parent\libs\lib"))!;
        var parent = _classifier.Classify(_git.Path(@"parent\libs"))!;

        Assert.Equal("lib", sub.RepoName);
        Assert.True(sub.IsSubmodule);
        Assert.Equal("parent", sub.ParentRepoName);
        Assert.Equal(WorktreeKind.Main, sub.Kind);
        Assert.Contains(@"\modules\", sub.CommonDir, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("parent", parent.RepoName);
        Assert.False(parent.IsSubmodule);
    }

    [Fact]
    public void Plain_folder_has_no_git_location()
    {
        _git.File(@"plain\tools\run.ps1");

        Assert.Null(_classifier.Classify(_git.Path(@"plain\tools")));
    }

    [Fact]
    public void Relative_gitdir_paths_are_resolved()
    {
        _git.InitRepo("foo");
        _git.Git("foo", "-c", "worktree.useRelativePaths=true", "worktree", "add", "-q", @"..\rel", "-b", "rel");
        Assert.DoesNotMatch(@"[A-Za-z]:[\\/]", File.ReadAllText(_git.Path(@"rel\.git")));

        var location = _classifier.Classify(_git.Path("rel"))!;

        Assert.Equal(WorktreeKind.Linked, location.Kind);
        Assert.Equal("foo", location.RepoName);
        Assert.Equal("rel", location.Branch);
    }

    [Fact]
    public void Classification_is_cached_per_worktree_and_refresh_rereads_head()
    {
        _git.InitRepo("foo", @"a\A.sln", @"b\B.sln");

        var first = _classifier.Classify(_git.Path(@"foo\a"));
        var second = _classifier.Classify(_git.Path(@"foo\b"));
        Assert.Same(first, second);

        _git.Git("foo", "checkout", "-q", "-b", "other");
        Assert.Equal("main", _classifier.Classify(_git.Path(@"foo\a"))!.Branch);

        var refreshed = _classifier.Refresh(_git.Path("foo"));
        Assert.Equal("other", refreshed!.Branch);
        Assert.Equal("other", _classifier.Classify(_git.Path(@"foo\a"))!.Branch);
    }

    [Fact]
    public void Broken_git_file_is_treated_as_no_git()
    {
        _git.File(@"broken\.git", "gitdir: ../does-not-exist/.git/worktrees/x\n");
        _git.File(@"broken\src\Foo.sln");

        Assert.Null(_classifier.Classify(_git.Path(@"broken\src")));
    }

    [Theory]
    [InlineData(@"D:\src\foo\.git", "foo")]
    [InlineData(@"D:\src\foo.git", "foo")]
    [InlineData(@"D:\src\foo\.bare", "foo")]
    [InlineData(@"D:\src\foo\.git\worktrees\wt", "foo")]
    [InlineData(@"D:\src\plainbare", "plainbare")]
    public void Repo_name_comes_from_the_common_dir(string commonDir, string expected)
    {
        Assert.Equal(expected, GitClassifier.RepoNameFromCommonDir(commonDir));
    }
}
