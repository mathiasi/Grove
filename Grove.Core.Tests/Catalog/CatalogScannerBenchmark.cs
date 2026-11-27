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
}
