using Grove.Core.Catalog;
using Grove.Core.Git;
using Grove.Core.Index;
using Grove.Core.Search;

namespace Grove.Core.Tests.Search;

public class SearchAndDisplayTests
{
    private static readonly DateTime Base = new(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly List<IndexedItem> _items = [];
    private readonly Dictionary<string, GitLocation> _locations = new(PathUtil.Comparer);

    private GitLocation Repo(string root, string repo, WorktreeKind kind, string? branch, string? parent = null)
    {
        var location = new GitLocation(root, root + @"\.git", @"D:\common\" + repo, repo, kind, branch, branch is null ? "abc1234" : null, parent);
        _locations[root] = location;
        return location;
    }

    private void File(string path, GitLocation? location, int minutesAfterBase = 0) =>
        _items.Add(new IndexedItem(path, ItemKind.File, Base.AddMinutes(minutesAfterBase), location?.WorktreeRoot, 0, ItemSource.Catalog));

    private SearchIndex Build() =>
        new(new IndexSnapshot(_items, _locations, [], [], Base, "fp"));

    private static ItemView ByPath(SearchIndex index, string path) =>
        index.Views.Single(v => v.Item.Path == path);

    [Fact]
    public void Unique_names_keep_the_plain_file_name()
    {
        File(@"D:\src\foo\Foo.sln", Repo(@"D:\src\foo", "foo", WorktreeKind.Main, "main"));

        Assert.Equal("Foo.sln", Assert.Single(Build().Views).Title);
    }

    [Fact]
    public void Duplicate_names_get_the_short_branch_and_main()
    {
        File(@"D:\src\foo\Foo.sln", Repo(@"D:\src\foo", "foo", WorktreeKind.Main, "develop"));
        File(@"D:\src\foo\.claude\worktrees\elated-x\Foo.sln", Repo(@"D:\src\foo\.claude\worktrees\elated-x", "foo", WorktreeKind.Linked, "pr/alice/main/reuseConnection"));
        File(@"D:\work\foo-wt\115\Foo.sln", Repo(@"D:\work\foo-wt\115", "foo", WorktreeKind.Linked, "squad/115-error-format"));
        File(@"D:\src\foo-det\Foo.sln", Repo(@"D:\src\foo-det", "foo", WorktreeKind.Linked, null));

        var index = Build();

        Assert.Equal("Foo.sln · main", ByPath(index, @"D:\src\foo\Foo.sln").Title);
        Assert.Equal("Foo.sln · reuseConnection", ByPath(index, @"D:\src\foo\.claude\worktrees\elated-x\Foo.sln").Title);
        Assert.Equal("Foo.sln · 115-error-format", ByPath(index, @"D:\work\foo-wt\115\Foo.sln").Title);
        Assert.Equal("Foo.sln · detached @ abc1234", ByPath(index, @"D:\src\foo-det\Foo.sln").Title);
    }

    [Fact]
    public void Colliding_labels_add_the_repo_then_the_worktree_then_the_folder()
    {
        File(@"D:\src\a\Build.sln", Repo(@"D:\src\a", "a", WorktreeKind.Main, "main"));
        File(@"D:\src\b\Build.sln", Repo(@"D:\src\b", "b", WorktreeKind.Main, "main"));
        var wt1 = Repo(@"D:\src\c-wt\one", "c", WorktreeKind.Linked, "team/fix");
        var wt2 = Repo(@"D:\src\c-wt\two", "c", WorktreeKind.Linked, "other/fix");
        File(@"D:\src\c-wt\one\Build.sln", wt1);
        File(@"D:\src\c-wt\two\Build.sln", wt2);
        File(@"D:\src\c-wt\two\tools\Build.sln", wt2);

        var index = Build();

        Assert.Equal("Build.sln · a · main", ByPath(index, @"D:\src\a\Build.sln").Title);
        Assert.Equal("Build.sln · b · main", ByPath(index, @"D:\src\b\Build.sln").Title);
        Assert.Equal("Build.sln · fix · one", ByPath(index, @"D:\src\c-wt\one\Build.sln").Title);
        Assert.Equal("Build.sln · fix · two", ByPath(index, @"D:\src\c-wt\two\Build.sln").Title);
        Assert.Equal("Build.sln · fix · two · tools", ByPath(index, @"D:\src\c-wt\two\tools\Build.sln").Title);
    }

    [Fact]
    public void Same_parent_folder_name_outside_git_falls_back_to_the_grandparent()
    {
        File(@"D:\a\alpha\Setup.sln", null);
        File(@"D:\b\alpha\Setup.sln", null);

        var index = Build();

        Assert.Equal("Setup.sln · alpha · a", ByPath(index, @"D:\a\alpha\Setup.sln").Title);
        Assert.Equal("Setup.sln · alpha · b", ByPath(index, @"D:\b\alpha\Setup.sln").Title);
    }

    [Fact]
    public void Duplicate_names_outside_git_use_the_parent_folder()
    {
        File(@"D:\tools\alpha\Setup.sln", null);
        File(@"D:\tools\beta\Setup.sln", null);

        var index = Build();

        Assert.Equal("Setup.sln · alpha", ByPath(index, @"D:\tools\alpha\Setup.sln").Title);
        Assert.Equal("Setup.sln · beta", ByPath(index, @"D:\tools\beta\Setup.sln").Title);
    }

    [Fact]
    public void Subtitles_and_tags_describe_the_location()
    {
        File(@"D:\src\foo\src\Foo.sln", Repo(@"D:\src\foo", "foo", WorktreeKind.Main, "main"));
        File(@"D:\src\foo-wt\feature-x\Foo2.sln", Repo(@"D:\src\foo-wt\feature-x", "foo", WorktreeKind.Linked, "feature-x"));
        File(@"D:\src\parent\libs\lib\Lib.sln", Repo(@"D:\src\parent\libs\lib", "lib", WorktreeKind.Main, "main", parent: "parent"));
        File(@"D:\tools\Plain.sln", null);

        var index = Build();

        var main = ByPath(index, @"D:\src\foo\src\Foo.sln");
        Assert.Equal(@"foo · main · D:\src\foo\src", main.Subtitle);
        Assert.Equal(["main", "main"], main.Tags);
        var linked = ByPath(index, @"D:\src\foo-wt\feature-x\Foo2.sln");
        Assert.Equal(@"foo · feature-x · feature-x · D:\src\foo-wt\feature-x", linked.Subtitle);
        Assert.Equal(["feature-x", "worktree"], linked.Tags);
        Assert.Equal(@"lib (submodule of parent) · main · D:\src\parent\libs\lib", ByPath(index, @"D:\src\parent\libs\lib\Lib.sln").Subtitle);
        var plain = ByPath(index, @"D:\tools\Plain.sln");
        Assert.Equal(@"D:\tools", plain.Subtitle);
        Assert.Equal(["no git"], plain.Tags);
    }

    [Fact]
    public void Tokens_match_across_name_repo_worktree_branch_and_folders()
    {
        File(@"D:\src\foo\Foo.sln", Repo(@"D:\src\foo", "foo", WorktreeKind.Main, "main"));
        File(@"D:\src\foo-wt\feature-x\Foo.sln", Repo(@"D:\src\foo-wt\feature-x", "foo", WorktreeKind.Linked, "feature-x"));
        File(@"D:\src\foo-wt\other\Foo.sln", Repo(@"D:\src\foo-wt\other", "foo", WorktreeKind.Linked, "topic/feature-y"));
        File(@"D:\src\bar\Bar.sln", Repo(@"D:\src\bar", "bar", WorktreeKind.Main, "main"));

        var index = Build();

        Assert.Equal([@"D:\src\foo-wt\feature-x\Foo.sln"], index.Search("foo feature-x").Select(v => v.Item.Path));
        Assert.Equal([@"D:\src\foo-wt\other\Foo.sln"], index.Search("FEATURE-Y").Select(v => v.Item.Path));
        Assert.Equal([@"D:\src\bar\Bar.sln"], index.Search("src bar").Select(v => v.Item.Path));
        Assert.Equal(2, index.Search("foo-wt").Count);
        Assert.Empty(index.Search("foo nothing-matches"));
    }

    [Fact]
    public void Results_are_ordered_by_launch_then_name_match_then_modified_time()
    {
        using var temp = new TempDir();
        var history = new LaunchHistory(temp.Path);
        var repo = Repo(@"D:\src\grove", "grove", WorktreeKind.Main, "main");
        File(@"D:\src\grove\Grove.sln", repo, minutesAfterBase: 1);
        File(@"D:\src\grove\tools\Tools.sln", repo, minutesAfterBase: 50);
        File(@"D:\src\grove\old\Old.sln", repo, minutesAfterBase: 10);
        File(@"D:\src\grove\newest\Newest.sln", repo, minutesAfterBase: 99);
        history.Record(@"D:\src\grove\old\Old.sln", Base.AddDays(1));

        var index = Build();

        Assert.Equal(
            [@"D:\src\grove\old\Old.sln", @"D:\src\grove\Grove.sln", @"D:\src\grove\newest\Newest.sln", @"D:\src\grove\tools\Tools.sln"],
            index.Search("grove", history).Select(v => v.Item.Path));
        Assert.Equal(
            [@"D:\src\grove\old\Old.sln", @"D:\src\grove\newest\Newest.sln", @"D:\src\grove\tools\Tools.sln", @"D:\src\grove\Grove.sln"],
            index.Search(string.Empty, history).Select(v => v.Item.Path));
    }

    [Fact]
    public void Labelled_text_always_carries_the_location()
    {
        var main = Repo(@"D:\src\grove", "grove", WorktreeKind.Main, "develop");
        var linked = Repo(@"D:\src\app\.claude\worktrees\mapper-intro-ba8024", "app", WorktreeKind.Linked, "pr/alice/mapper-intro-ba8024");
        var squad = Repo(@"D:\work\team-app-wt\115", "team-app", WorktreeKind.Linked, "squad/115-error-format");
        var detached = Repo(@"D:\src\det", "det", WorktreeKind.Linked, null);
        var sub = Repo(@"D:\src\parent\libs\lib", "lib", WorktreeKind.Main, "main", parent: "parent");
        File(@"D:\src\grove\Grove.sln", main);
        File(@"D:\src\app\.claude\worktrees\mapper-intro-ba8024\src\App.slnx", linked);
        File(@"D:\work\team-app-wt\115\Squad.sln", squad);
        File(@"D:\src\det\Det.sln", detached);
        File(@"D:\src\parent\libs\lib\Lib.sln", sub);
        File(@"D:\tools\Setup.sln", null);
        _items.Add(new IndexedItem(linked.WorktreeRoot, ItemKind.Folder, Base, linked.WorktreeRoot, 0, ItemSource.Catalog));
        _items.Add(new IndexedItem(main.WorktreeRoot, ItemKind.Folder, Base, main.WorktreeRoot, 0, ItemSource.Catalog));

        var index = Build();
        string Title(string path) => ByPath(index, path).LabelledTitle;
        string Subtitle(string path) => ByPath(index, path).LabelledSubtitle;

        Assert.Equal("Grove.sln · main", Title(@"D:\src\grove\Grove.sln"));
        Assert.Equal(@"main · develop · grove · D:\src\grove", Subtitle(@"D:\src\grove\Grove.sln"));
        Assert.Equal("App.slnx · mapper-intro-ba8024", Title(@"D:\src\app\.claude\worktrees\mapper-intro-ba8024\src\App.slnx"));
        Assert.Equal(@"worktree · pr/alice/mapper-intro-ba8024 · app · D:\src\app\.claude\worktrees\mapper-intro-ba8024\src", Subtitle(@"D:\src\app\.claude\worktrees\mapper-intro-ba8024\src\App.slnx"));
        Assert.Equal("Squad.sln · 115-error-format", Title(@"D:\work\team-app-wt\115\Squad.sln"));
        Assert.Equal("Det.sln · detached @ abc1234", Title(@"D:\src\det\Det.sln"));
        Assert.Equal(@"worktree · detached @ abc1234 · det · D:\src\det", Subtitle(@"D:\src\det\Det.sln"));
        Assert.Equal(@"main · main · lib (submodule of parent) · D:\src\parent\libs\lib", Subtitle(@"D:\src\parent\libs\lib\Lib.sln"));
        Assert.Equal("Setup.sln · no git", Title(@"D:\tools\Setup.sln"));
        Assert.Equal(@"no git · D:\tools", Subtitle(@"D:\tools\Setup.sln"));

        // A worktree folder named after its branch does not repeat itself; the main checkout folder says "main".
        Assert.Equal("mapper-intro-ba8024", Title(linked.WorktreeRoot));
        Assert.Equal("grove · main", Title(main.WorktreeRoot));
    }

    [Fact]
    public void Labelled_title_keeps_an_existing_disambiguation_suffix()
    {
        File(@"D:\src\foo\Foo.sln", Repo(@"D:\src\foo", "foo", WorktreeKind.Main, "main"));
        File(@"D:\src\foo-wt\x\Foo.sln", Repo(@"D:\src\foo-wt\x", "foo", WorktreeKind.Linked, "feature/x"));

        var index = Build();

        Assert.Equal("Foo.sln · main", ByPath(index, @"D:\src\foo\Foo.sln").LabelledTitle);
        Assert.Equal("Foo.sln · x", ByPath(index, @"D:\src\foo-wt\x\Foo.sln").LabelledTitle);
    }

    [Fact]
    public void Name_match_mode_drops_items_that_only_match_on_their_path()
    {
        var repo = Repo(@"D:\src\code-tools", "code-tools", WorktreeKind.Main, "main");
        File(@"D:\src\code-tools\Build.sln", repo);
        File(@"D:\src\code-tools\VsCodeHelper.sln", repo);
        var feature = Repo(@"D:\src\foo-wt\feature-x", "foo", WorktreeKind.Linked, "feature-x");
        File(@"D:\src\foo-wt\feature-x\Foo.sln", feature);

        var index = Build();

        Assert.Equal(2, index.Search("code").Count);
        Assert.Equal([@"D:\src\code-tools\VsCodeHelper.sln"], index.Search("code", requireNameMatch: true).Select(v => v.Item.Path));
        Assert.Equal([@"D:\src\foo-wt\feature-x\Foo.sln"], index.Search("foo feature-x", requireNameMatch: true).Select(v => v.Item.Path));
        Assert.Empty(index.Search(string.Empty, requireNameMatch: true));
    }

    [Fact]
    public void Results_are_capped()
    {
        for (var i = 0; i < 300; i++)
        {
            File($@"D:\many\{i}\Item{i}.sln", null, i);
        }

        Assert.Equal(SearchIndex.DefaultMaxResults, Build().Search(null).Count);
        Assert.Equal(5, Build().Search("item", maxResults: 5).Count);
    }

    [Theory]
    [InlineData("pr/alice/main/reuseConnection", "reuseConnection")]
    [InlineData("main", "main")]
    [InlineData("claude/brave-turing-1a2b3c", "brave-turing-1a2b3c")]
    [InlineData("trailing/", "trailing/")]
    public void Short_branch_is_the_last_segment(string branch, string expected)
    {
        Assert.Equal(expected, ItemPresenter.ShortBranch(branch));
    }
}
