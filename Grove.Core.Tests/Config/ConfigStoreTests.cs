using Grove.Core.Config;

namespace Grove.Core.Tests.Config;

public class ConfigStoreTests
{
    [Fact]
    public void Load_creates_default_file_when_missing()
    {
        using var temp = new TempDir();
        using var store = new ConfigStore(temp.Combine("Grove"));

        var result = store.Load();

        Assert.True(File.Exists(store.FilePath));
        Assert.Empty(result.Problems);
        var config = Assert.IsType<GroveConfig>(result.Config);
        var entry = Assert.Single(config.Catalog);
        Assert.Equal(@"D:\src", entry.Path);
        Assert.Equal("*.sln;*.slnx", entry.Patterns);
        Assert.Equal(10, entry.Depth);
        Assert.Equal(FolderResults.RepoRoots, entry.Folders);
        Assert.Empty(entry.Exclude);
        Assert.Equal(["bin", "obj", "node_modules", ".git", ".vs", "packages"], config.SkipFolderNames);
        Assert.Collection(
            config.OpenWith,
            r =>
            {
                Assert.Equal("*.code-workspace", r.Pattern);
                Assert.Equal("code", r.Command);
                Assert.Equal("\"{path}\"", r.Args);
                Assert.True(r.Default);
            },
            r =>
            {
                Assert.Equal("*.ps1", r.Pattern);
                Assert.Equal("wt.exe", r.Command);
                Assert.False(r.Default);
            });
    }

    [Fact]
    public void Load_reads_existing_file_without_overwriting_it()
    {
        using var temp = new TempDir();
        var path = temp.File(@"Grove\grove.json", """{ "catalog": [ { "path": "C:\\code", "patterns": "*.ps1" } ] }""");
        using var store = new ConfigStore(temp.Combine("Grove"));

        var result = store.Load();

        Assert.Equal(@"C:\code", Assert.Single(result.Config!.Catalog).Path);
        Assert.Contains("C:\\\\code", File.ReadAllText(path));
    }

    [Fact]
    public void Parse_accepts_comments_and_trailing_commas()
    {
        var result = ConfigStore.Parse("""
            // leading comment
            {
              "catalog": [
                { "path": "C:\\a", "patterns": "*.sln", /* inline */ },
              ],
            }
            """);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Problems);
        Assert.Single(result.Config!.Catalog);
    }

    [Fact]
    public void Parse_reports_line_and_column_of_syntax_errors()
    {
        var result = ConfigStore.Parse("""
            {
              "catalog": [
                { "path": "C:\\a" "patterns": "*.sln" }
              ]
            }
            """);

        Assert.False(result.Succeeded);
        var problem = Assert.Single(result.Problems);
        Assert.StartsWith("grove.json line 3, column ", problem);
    }

    [Fact]
    public void Parse_rejects_unknown_properties_so_typos_are_noticed()
    {
        var result = ConfigStore.Parse("""{ "catalog": [ { "path": "C:\\a", "patern": "*.sln" } ] }""");

        Assert.False(result.Succeeded);
        Assert.Contains("patern", Assert.Single(result.Problems));
    }

    [Fact]
    public void Parse_drops_invalid_entries_and_keeps_the_rest()
    {
        var result = ConfigStore.Parse("""
            {
              "catalog": [
                { "path": "", "patterns": "*.sln" },
                { "path": "C:\\ok", "patterns": "*.sln" },
                { "path": "C:\\neg", "patterns": "*.sln", "depth": -1 },
                { "path": "C:\\nopatterns", "patterns": " ; " }
              ],
              "openWith": [
                { "pattern": "*.ps1", "command": "" },
                { "pattern": "*.txt", "command": "notepad.exe" }
              ]
            }
            """);

        Assert.True(result.Succeeded);
        Assert.Equal(@"C:\ok", Assert.Single(result.Config!.Catalog).Path);
        var rule = Assert.Single(result.Config.OpenWith);
        Assert.Equal("Open with notepad", rule.Name);
        Assert.Equal(
            [
                "catalog[0]: \"path\" is missing.",
                "catalog[2]: \"depth\" must be 0 or more.",
                "catalog[3]: \"patterns\" is missing.",
                "openWith[0]: \"command\" is missing.",
            ],
            result.Problems);
    }

    [Fact]
    public void Parse_allows_no_patterns_when_all_folders_are_results()
    {
        var result = ConfigStore.Parse("""{ "catalog": [ { "path": "C:\\a", "folders": "all" } ] }""");

        Assert.Empty(result.Problems);
        Assert.Equal(FolderResults.All, Assert.Single(result.Config!.Catalog).Folders);
    }

    [Theory]
    [InlineData("none", FolderResults.None)]
    [InlineData("repoRoots", FolderResults.RepoRoots)]
    [InlineData("all", FolderResults.All)]
    public void Parse_reads_folder_modes(string text, FolderResults expected)
    {
        var result = ConfigStore.Parse($$"""{ "catalog": [ { "path": "C:\\a", "patterns": "*", "folders": "{{text}}" } ] }""");

        Assert.Equal(expected, Assert.Single(result.Config!.Catalog).Folders);
    }

    [Fact]
    public void Parse_expands_environment_variables_and_normalizes_paths()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var result = ConfigStore.Parse("""
            { "catalog": [ { "path": "%USERPROFILE%/source/", "patterns": "*.sln", "exclude": ["%USERPROFILE%\\source\\big\\"] } ] }
            """);

        var entry = Assert.Single(result.Config!.Catalog);
        Assert.Equal(Path.Combine(userProfile, "source"), entry.Path);
        Assert.Equal(Path.Combine(userProfile, "source", "big"), Assert.Single(entry.Exclude));
    }

    [Fact]
    public async Task Changed_is_raised_after_the_file_is_saved()
    {
        using var temp = new TempDir();
        using var store = new ConfigStore(temp.Path);
        store.Load();
        var changed = new TaskCompletionSource();
        store.Changed += (_, _) => changed.TrySetResult();
        store.StartWatching();

        await File.WriteAllTextAsync(store.FilePath, DefaultConfig.Json.Replace("\"depth\": 10", "\"depth\": 3", StringComparison.Ordinal), TestContext.Current.CancellationToken);

        var finished = await Task.WhenAny(changed.Task, Task.Delay(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Same(changed.Task, finished);
        Assert.Equal(3, store.Load().Config!.Catalog[0].Depth);
    }
}
