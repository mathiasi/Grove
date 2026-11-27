using Grove.Core.Git;

namespace Grove.Core.Tests.Git;

public class WorktreeEnumeratorTests : IDisposable
{
    private readonly GitSandbox _git = new();

    public void Dispose()
    {
        _git.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void Lists_main_and_linked_worktrees_inside_and_outside_the_repo_folder()
    {
        var repo = _git.InitRepo(@"catalog\foo");
        _git.Git(@"catalog\foo", "worktree", "add", "-q", @".claude\worktrees\nested", "-b", "nested");
        _git.Git(@"catalog\foo", "worktree", "add", "-q", @"..\foo-wt\sibling", "-b", "sibling");
        _git.Git(@"catalog\foo", "worktree", "add", "-q", @"..\..\elsewhere\outside", "-b", "outside");

        var worktrees = WorktreeEnumerator.List(Path.Combine(repo, ".git"));

        Assert.Equal(repo, worktrees[0].Root);
        Assert.True(worktrees[0].IsMainCheckout);
        Assert.Equal(
            new[]
            {
                _git.Path(@"catalog\foo\.claude\worktrees\nested"),
                _git.Path(@"catalog\foo-wt\sibling"),
                _git.Path(@"elsewhere\outside"),
            }.Order(PathUtil.Comparer),
            worktrees.Skip(1).Select(w => w.Root).Order(PathUtil.Comparer));
        Assert.All(worktrees.Skip(1), w => Assert.False(w.IsMainCheckout));
    }

    [Fact]
    public void Skips_prunable_worktrees_and_keeps_locked_ones()
    {
        var repo = _git.InitRepo("foo");
        _git.Git("foo", "worktree", "add", "-q", @"..\gone", "-b", "gone");
        _git.Git("foo", "worktree", "add", "-q", @"..\kept", "-b", "kept");
        _git.Git("foo", "worktree", "lock", @"..\kept");
        Directory.Delete(_git.Path("gone"), recursive: true);

        var worktrees = WorktreeEnumerator.List(Path.Combine(repo, ".git"));

        Assert.DoesNotContain(worktrees, w => w.Root.EndsWith(@"\gone", StringComparison.OrdinalIgnoreCase));
        var kept = Assert.Single(worktrees, w => w.Root.EndsWith(@"\kept", StringComparison.OrdinalIgnoreCase));
        Assert.True(kept.IsLocked);
    }

    [Fact]
    public void Finds_worktrees_recorded_with_relative_paths()
    {
        var repo = _git.InitRepo("foo");
        _git.Git("foo", "-c", "worktree.useRelativePaths=true", "worktree", "add", "-q", @"..\rel", "-b", "rel");

        var worktrees = WorktreeEnumerator.List(Path.Combine(repo, ".git"));

        Assert.Contains(worktrees, w => PathUtil.Comparer.Equals(w.Root, _git.Path("rel")));
    }

    [Fact]
    public void Bare_repo_has_no_main_checkout()
    {
        _git.InitRepo("origin");
        _git.Git(string.Empty, "clone", "-q", "--bare", "origin", "bare.git");
        _git.Git("bare.git", "worktree", "add", "-q", @"..\wt\main", "main");

        var worktrees = WorktreeEnumerator.List(_git.Path("bare.git"));

        var only = Assert.Single(worktrees);
        Assert.Equal(_git.Path(@"wt\main"), only.Root);
        Assert.False(only.IsMainCheckout);
    }

    [Fact]
    public void Repo_without_linked_worktrees_lists_just_the_main_checkout()
    {
        var repo = _git.InitRepo("solo");

        var only = Assert.Single(WorktreeEnumerator.List(Path.Combine(repo, ".git")));

        Assert.Equal(repo, only.Root);
    }
}
