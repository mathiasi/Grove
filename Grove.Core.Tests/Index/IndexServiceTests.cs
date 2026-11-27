using Grove.Core.Index;

namespace Grove.Core.Tests.Index;

public class IndexServiceTests : IDisposable
{
    private readonly GitSandbox _git = new();

    public void Dispose()
    {
        _git.Dispose();
        GC.SuppressFinalize(this);
    }

    private string WriteConfig(string patterns)
    {
        var dataDir = _git.Path("data");
        var catalog = _git.Path("catalog").Replace(@"\", @"\\", StringComparison.Ordinal);
        _git.File(@"data\grove.json", $$"""
            { "catalog": [ { "path": "{{catalog}}", "patterns": "{{patterns}}", "depth": 4, "folders": "none" } ], "skipFolderNames": ["bin"] }
            """);
        return dataDir;
    }

    private static async Task WaitUntil(IndexService service, Func<IndexService, bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition(service))
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the index service.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Builds_saves_and_reloads_the_index()
    {
        _git.InitRepo(@"catalog\foo", "Foo.sln");
        var dataDir = WriteConfig("*.sln");

        using (var first = new IndexService(dataDir, includeVsRecent: () => false))
        {
            first.Start();
            await WaitUntil(first, s => !s.IsRefreshing && s.Search.Views.Count == 1);
            Assert.Empty(first.ConfigProblems);
            Assert.True(File.Exists(Path.Combine(dataDir, IndexCache.FileName)));
            Assert.NotNull(first.LastFullScanDuration);
        }

        using var second = new IndexService(dataDir, includeVsRecent: () => false);
        second.Start();
        await WaitUntil(second, s => s.Search.Views.Count == 1);
        Assert.Equal(_git.Path(@"catalog\foo\Foo.sln"), second.Search.Views[0].Item.Path);
    }

    [Fact]
    public async Task Saving_grove_json_rebuilds_with_the_new_patterns()
    {
        _git.InitRepo(@"catalog\foo", "Foo.sln", "Foo.slnx");
        var dataDir = WriteConfig("*.sln");
        using var service = new IndexService(dataDir, includeVsRecent: () => false);
        service.Start();
        await WaitUntil(service, s => !s.IsRefreshing && s.Search.Views.Count == 1);

        WriteConfig("*.sln;*.slnx");

        await WaitUntil(service, s => !s.IsRefreshing && s.Search.Views.Count == 2);
    }

    [Fact]
    public async Task Broken_grove_json_keeps_the_last_good_config_and_reports_the_problem()
    {
        _git.InitRepo(@"catalog\foo", "Foo.sln");
        var dataDir = WriteConfig("*.sln");
        using var service = new IndexService(dataDir, includeVsRecent: () => false);
        service.Start();
        await WaitUntil(service, s => !s.IsRefreshing && s.Search.Views.Count == 1);

        await File.WriteAllTextAsync(Path.Combine(dataDir, "grove.json"), "{ broken", TestContext.Current.CancellationToken);

        await WaitUntil(service, s => s.ConfigProblems.Count > 0);
        Assert.StartsWith("grove.json line 1", service.ConfigProblems[0], StringComparison.Ordinal);
        Assert.Single(service.Search.Views);
    }

    [Fact]
    public async Task Page_open_picks_up_a_new_worktree()
    {
        _git.InitRepo(@"catalog\foo", "Foo.sln");
        var dataDir = WriteConfig("*.sln");
        using var service = new IndexService(dataDir, includeVsRecent: () => false) { CheckThrottle = TimeSpan.Zero };
        service.Start();
        await WaitUntil(service, s => !s.IsRefreshing && s.Search.Views.Count == 1);

        _git.Git(@"catalog\foo", "worktree", "add", "-q", @"..\..\outside\new-wt", "-b", "new-wt");
        service.OnPageOpened();

        await WaitUntil(service, s => !s.IsRefreshing && s.Search.Views.Count == 2);
        Assert.Contains(service.Search.Views, v => v.Location?.Branch == "new-wt");
    }
}
