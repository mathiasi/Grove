using System.Diagnostics;
using Grove.Core.Catalog;
using Grove.Core.Git;

namespace Grove.Core.Tests.Catalog;

/// <summary>
/// Opt-in timing run against a real folder. Set GROVE_BENCH_ROOT (e.g. D:\src) and optionally
/// GROVE_BENCH_DEPTH / GROVE_BENCH_PATTERNS, then run the tests. Results go to the test output and
/// to %TEMP%\grove-bench.txt.
/// </summary>
public class CatalogScannerBenchmark
{
    [Fact]
    public void Full_scan_of_a_real_catalog()
    {
        var root = Environment.GetEnvironmentVariable("GROVE_BENCH_ROOT");
        Assert.SkipWhen(string.IsNullOrEmpty(root), "Set GROVE_BENCH_ROOT to run the scan benchmark.");

        var depth = int.TryParse(Environment.GetEnvironmentVariable("GROVE_BENCH_DEPTH"), out var d) ? d : 10;
        var patterns = Environment.GetEnvironmentVariable("GROVE_BENCH_PATTERNS") ?? "*.sln;*.slnx";
        var entry = new Grove.Core.Config.CatalogEntry
        {
            Path = PathUtil.Normalize(root!),
            Patterns = patterns,
            Depth = depth,
            Folders = Grove.Core.Config.FolderResults.RepoRoots,
        };
        var classifier = new GitClassifier();
        var scanner = new CatalogScanner(classifier, ["bin", "obj", "node_modules", ".git", ".vs", "packages"]);

        var result = scanner.Scan([entry], TestContext.Current.CancellationToken);

        var classify = Stopwatch.StartNew();
        var locations = result.Roots.Select(r => classifier.ClassifyRoot(r.Path)).Where(l => l is not null).ToList();
        classify.Stop();

        var files = result.Items.Count(i => i.Kind == ItemKind.File);
        var summary =
            $"root={entry.Path} depth={depth} patterns={patterns}{Environment.NewLine}" +
            $"scan: {result.Elapsed.TotalSeconds:F1}s, {result.DirectoriesVisited:N0} folders, {files:N0} files, " +
            $"{result.Items.Count - files:N0} folder results, {result.Roots.Count:N0} worktree roots{Environment.NewLine}" +
            $"classify roots: {classify.Elapsed.TotalMilliseconds:F0} ms for {locations.Count:N0} locations, " +
            $"{locations.Select(l => l!.CommonDir).Distinct(PathUtil.Comparer).Count():N0} repos, " +
            $"{locations.Count(l => l!.Kind == WorktreeKind.Linked):N0} linked, {locations.Count(l => l!.IsSubmodule):N0} submodules";
        TestContext.Current.TestOutputHelper?.WriteLine(summary);
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "grove-bench.txt"), summary);
    }

    [Fact]
    public void Index_search_and_cache_on_a_real_catalog()
    {
        var root = Environment.GetEnvironmentVariable("GROVE_BENCH_ROOT");
        Assert.SkipWhen(string.IsNullOrEmpty(root), "Set GROVE_BENCH_ROOT to run the index benchmark.");

        var config = new Grove.Core.Config.GroveConfig
        {
            Catalog = [new Grove.Core.Config.CatalogEntry { Path = PathUtil.Normalize(root!), Patterns = "*.sln;*.slnx", Depth = 10 }],
            SkipFolderNames = ["bin", "obj", "node_modules", ".git", ".vs", "packages"],
        };
        var lines = new List<string>();
        var timer = Stopwatch.StartNew();
        var snapshot = new Grove.Core.Index.IndexBuilder(config, () => Grove.Core.VisualStudio.VsRecentReader.ReadAll()).BuildFull(TestContext.Current.CancellationToken);
        lines.Add($"full build: {timer.Elapsed.TotalSeconds:F1}s, {snapshot.Items.Count:N0} items, {snapshot.Locations.Count:N0} locations, " +
            $"{snapshot.Items.Count(i => i.Source == Grove.Core.Index.ItemSource.VisualStudioRecent):N0} from VS recent");

        timer.Restart();
        var report = Grove.Core.Index.FreshnessChecker.Check(snapshot);
        lines.Add($"freshness check: {timer.Elapsed.TotalMilliseconds:F1} ms, changes={report.HasChanges}");

        timer.Restart();
        var search = new Grove.Core.Search.SearchIndex(snapshot);
        lines.Add($"present (titles/subtitles): {timer.Elapsed.TotalMilliseconds:F0} ms; " +
            $"{search.Views.Count(v => v.Title.Contains(" · ", StringComparison.Ordinal)):N0} titles needed a suffix");

        foreach (var query in new[] { string.Empty, "d", "devops", "devops main", "platform pipeline", "grove" })
        {
            timer.Restart();
            const int runs = 20;
            var count = 0;
            for (var i = 0; i < runs; i++)
            {
                count = search.Search(query).Count;
            }

            lines.Add($"search '{query}': {timer.Elapsed.TotalMilliseconds / runs:F2} ms avg, {count} shown");
        }

        using var temp = new TempDir();
        var cache = new Grove.Core.Index.IndexCache(temp.Path);
        timer.Restart();
        cache.Save(snapshot);
        var saveMs = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        var loaded = cache.Load();
        lines.Add($"cache: {new FileInfo(cache.FilePath).Length / 1024:N0} KB, save {saveMs:F0} ms, load {timer.Elapsed.TotalMilliseconds:F0} ms ({loaded?.Items.Count:N0} items)");

        var sample = search.Search("devops").Take(5).Select(v => $"  {v.Title}  |  {v.Subtitle}  |  [{string.Join(", ", v.Tags)}]");
        var summary = string.Join(Environment.NewLine, lines.Concat(["sample 'devops':"]).Concat(sample));
        TestContext.Current.TestOutputHelper?.WriteLine(summary);
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "grove-bench-index.txt"), summary);
    }
}
