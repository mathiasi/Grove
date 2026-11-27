using Grove.Core.Catalog;
using Grove.Core.Git;
using Grove.Core.Index;

namespace Grove.Core.Tests.Index;

public class IndexPersistenceTests
{
    private static IndexSnapshot SampleSnapshot()
    {
        var main = new GitLocation(@"D:\src\foo", @"D:\src\foo\.git", @"D:\src\foo\.git", "foo", WorktreeKind.Main, "main", null, null);
        var linked = new GitLocation(@"D:\src\foo-wt\x", @"D:\src\foo\.git\worktrees\x", @"D:\src\foo\.git", "foo", WorktreeKind.Linked, null, "1a2b3c4", "parent");
        var when = new DateTime(2026, 11, 27, 10, 0, 0, DateTimeKind.Utc);
        return new IndexSnapshot(
            [
                new IndexedItem(@"D:\src\foo\Foo.sln", ItemKind.File, when, @"D:\src\foo", 0, ItemSource.Catalog),
                new IndexedItem(@"D:\src\foo-wt\x", ItemKind.Folder, when, @"D:\src\foo-wt\x", 0, ItemSource.Catalog),
                new IndexedItem(@"D:\plain\Plain.sln", ItemKind.File, when, null, -1, ItemSource.VisualStudioRecent),
            ],
            new Dictionary<string, GitLocation>(PathUtil.Comparer) { [main.WorktreeRoot] = main, [linked.WorktreeRoot] = linked },
            [new WorktreeStamp(@"D:\src\foo", 0, when, when.AddMinutes(1))],
            [new FolderStamp(@"D:\src", when, null), new FolderStamp(@"D:\src\foo\.git\worktrees", DateTime.MinValue, @"D:\src\foo\.git")],
            when,
            "ABCDEF0123456789");
    }

    [Fact]
    public void Cache_round_trips_a_snapshot()
    {
        using var temp = new TempDir();
        var cache = new IndexCache(temp.Path);
        var original = SampleSnapshot();

        cache.Save(original);
        var loaded = cache.Load()!;

        Assert.Equal(original.Items, loaded.Items);
        Assert.Equal(original.Worktrees, loaded.Worktrees);
        Assert.Equal(original.Folders, loaded.Folders);
        Assert.Equal(original.BuiltUtc, loaded.BuiltUtc);
        Assert.Equal(original.ConfigFingerprint, loaded.ConfigFingerprint);
        Assert.Equal(original.Locations[@"D:\src\foo-wt\x"], loaded.Locations[@"d:\SRC\foo-wt\x"]);
        Assert.Equal(original.Locations[@"D:\src\foo"], loaded.Locations[@"D:\src\foo"]);
    }

    [Fact]
    public void Cache_file_is_compact_json_with_readable_enums()
    {
        using var temp = new TempDir();
        var cache = new IndexCache(temp.Path);

        cache.Save(SampleSnapshot());
        var json = File.ReadAllText(cache.FilePath);

        Assert.Contains("\"kind\":\"Folder\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("branchDisplay", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"name\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_corrupt_or_old_cache_loads_as_null()
    {
        using var temp = new TempDir();
        var cache = new IndexCache(temp.Path);
        Assert.Null(cache.Load());

        File.WriteAllText(cache.FilePath, "{ not json");
        Assert.Null(cache.Load());

        File.WriteAllText(cache.FilePath, """{ "version": 0, "items": [] }""");
        Assert.Null(cache.Load());
    }

    [Fact]
    public void Launch_history_persists_and_versions()
    {
        using var temp = new TempDir();
        var history = new LaunchHistory(temp.Path);
        var when = new DateTime(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc);

        var changes = 0;
        history.Changed += (_, _) => changes++;
        history.Record(@"D:\src\foo\Foo.sln", when);
        var version = history.Version;
        history.Record(@"D:\src\bar\Bar.sln", when.AddMinutes(5));

        Assert.True(history.Version > version);
        Assert.Equal(2, changes);
        var reloaded = new LaunchHistory(temp.Path);
        reloaded.Load();
        Assert.Equal(when, reloaded.LastLaunched(@"d:\SRC\foo\foo.sln"));
        Assert.Equal(when.AddMinutes(5), reloaded.LastLaunched(@"D:\src\bar\Bar.sln"));
        Assert.Null(reloaded.LastLaunched(@"D:\nope.sln"));
    }
}
