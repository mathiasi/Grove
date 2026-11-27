using System.Security.Cryptography;
using System.Text;
using Grove.Core.Catalog;
using Grove.Core.Config;
using Grove.Core.Git;
using Grove.Core.VisualStudio;

namespace Grove.Core.Index;

/// <summary>Builds index snapshots: a full catalog scan, or a cheap update of an existing snapshot.</summary>
public sealed class IndexBuilder
{
    private readonly GroveConfig _config;
    private readonly Func<IReadOnlyList<VsRecentItem>>? _vsRecent;

    /// <param name="config">The catalog to index.</param>
    /// <param name="vsRecent">Source of Visual Studio recent solutions, or null to leave them out.</param>
    public IndexBuilder(GroveConfig config, Func<IReadOnlyList<VsRecentItem>>? vsRecent = null)
    {
        _config = config;
        _vsRecent = vsRecent;
        Fingerprint = ComputeFingerprint(config, vsRecent is not null);
    }

    /// <summary>Identifies this config; stored in snapshots so a changed config forces a rebuild.</summary>
    public string Fingerprint { get; }

    /// <summary>Scans the whole catalog. Takes seconds on a large catalog; run it in the background.</summary>
    public IndexSnapshot BuildFull(CancellationToken cancellationToken = default)
    {
        var classifier = new GitClassifier();
        var scanner = new CatalogScanner(classifier, _config.SkipFolderNames);
        var scan = scanner.Scan(_config.Catalog, cancellationToken);

        var items = new Dictionary<string, IndexedItem>(PathUtil.Comparer);
        foreach (var found in scan.Items)
        {
            items[found.Path] = FromFound(found);
        }

        var rootEntries = scan.Roots.ToDictionary(r => r.Path, r => r.EntryIndex, PathUtil.Comparer);
        AddVisualStudioRecent(items, rootEntries, classifier, cancellationToken);
        return Assemble(items.Values, rootEntries, classifier);
    }

    /// <summary>Applies the changes a <see cref="FreshnessChecker"/> found, rescanning only affected worktrees.</summary>
    public IndexSnapshot Update(IndexSnapshot current, FreshnessReport changes, CancellationToken cancellationToken = default)
    {
        if (changes.NeedsFullRebuild || current.IsEmpty || current.ConfigFingerprint != Fingerprint)
        {
            return BuildFull(cancellationToken);
        }

        var classifier = new GitClassifier();
        var scanner = new CatalogScanner(classifier, _config.SkipFolderNames);
        var items = current.Items.ToDictionary(i => i.Path, PathUtil.Comparer);
        var rootEntries = current.Worktrees.ToDictionary(w => w.Root, w => w.EntryIndex, PathUtil.Comparer);

        foreach (var root in changes.Removed)
        {
            RemoveUnder(items, root);
            foreach (var nested in rootEntries.Keys.Where(r => PathUtil.IsSameOrUnder(r, root)).ToList())
            {
                rootEntries.Remove(nested);
            }
        }

        var rescans = changes.Added
            .Concat(changes.ContentChanged.Where(rootEntries.ContainsKey).Select(r => (Root: r, EntryIndex: rootEntries[r])))
            .Where(r => r.EntryIndex >= 0 && r.EntryIndex < _config.Catalog.Count)
            .DistinctBy(r => r.Root, PathUtil.Comparer);
        foreach (var (root, entryIndex) in rescans)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RemoveUnder(items, root);
            var scan = scanner.ScanWorktree(root, _config.Catalog[entryIndex], entryIndex, cancellationToken);
            foreach (var found in scan.Items)
            {
                items[found.Path] = FromFound(found);
            }

            foreach (var scannedRoot in scan.Roots)
            {
                rootEntries[scannedRoot.Path] = scannedRoot.EntryIndex;
            }
        }

        // Drop items whose file vanished (e.g. VS recent entries) without rescanning.
        foreach (var gone in items.Values.Where(i => i.Source == ItemSource.VisualStudioRecent && !File.Exists(i.Path)).ToList())
        {
            items.Remove(gone.Path);
        }

        // Reclassifying every root re-reads HEAD, which covers branch switches.
        return Assemble(items.Values, rootEntries, classifier);
    }

    internal static string ComputeFingerprint(GroveConfig config, bool includeVsRecent)
    {
        var text = new StringBuilder();
        foreach (var entry in config.Catalog)
        {
            text.Append(entry.Path).Append('|').Append(entry.Patterns).Append('|').Append(entry.Depth)
                .Append('|').Append(entry.Folders).Append('|').AppendJoin(';', entry.Exclude).Append('\n');
        }

        text.AppendJoin(';', config.SkipFolderNames.Order(StringComparer.OrdinalIgnoreCase)).Append('\n').Append(includeVsRecent);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString().ToUpperInvariant())))[..16];
    }

    private static IndexedItem FromFound(FoundItem found) =>
        new(found.Path, found.Kind, found.LastWriteUtc, found.WorktreeRoot, found.EntryIndex, ItemSource.Catalog);

    private static void RemoveUnder(Dictionary<string, IndexedItem> items, string root)
    {
        foreach (var path in items.Keys.Where(p => PathUtil.IsSameOrUnder(p, root)).ToList())
        {
            items.Remove(path);
        }
    }

    /// <summary>
    /// Adds VS recent solutions, and the same solution in every other worktree of its repo
    /// (same path relative to the worktree root), even when they are outside the catalog.
    /// </summary>
    private void AddVisualStudioRecent(
        Dictionary<string, IndexedItem> items,
        Dictionary<string, int> rootEntries,
        GitClassifier classifier,
        CancellationToken cancellationToken)
    {
        if (_vsRecent is null)
        {
            return;
        }

        foreach (var recent in _vsRecent())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (items.ContainsKey(recent.Path) || !File.Exists(recent.Path))
            {
                continue;
            }

            var location = classifier.Classify(Path.GetDirectoryName(recent.Path)!);
            AddRecent(items, rootEntries, recent.Path, location?.WorktreeRoot);
            if (location is null)
            {
                continue;
            }

            var relative = Path.GetRelativePath(location.WorktreeRoot, recent.Path);
            foreach (var worktree in WorktreeEnumerator.List(location.CommonDir))
            {
                var sibling = Path.Combine(worktree.Root, relative);
                if (!items.ContainsKey(sibling) && File.Exists(sibling))
                {
                    AddRecent(items, rootEntries, sibling, worktree.Root);
                }
            }
        }
    }

    private static void AddRecent(Dictionary<string, IndexedItem> items, Dictionary<string, int> rootEntries, string path, string? root)
    {
        items[path] = new IndexedItem(path, ItemKind.File, File.GetLastWriteTimeUtc(path), root, -1, ItemSource.VisualStudioRecent);
        if (root is not null)
        {
            rootEntries.TryAdd(root, -1);
        }
    }

    private IndexSnapshot Assemble(IEnumerable<IndexedItem> items, Dictionary<string, int> rootEntries, GitClassifier classifier)
    {
        var locations = new Dictionary<string, GitLocation>(PathUtil.Comparer);
        foreach (var root in rootEntries.Keys)
        {
            if (classifier.ClassifyRoot(root) is { } location)
            {
                locations[root] = location;
            }
        }

        var finalItems = new List<IndexedItem>();
        foreach (var item in items)
        {
            if (item.WorktreeRoot is not null && !locations.ContainsKey(item.WorktreeRoot))
            {
                if (classifier.ClassifyRoot(item.WorktreeRoot) is { } location)
                {
                    locations[item.WorktreeRoot] = location;
                }
                else
                {
                    finalItems.Add(item with { WorktreeRoot = null });
                    continue;
                }
            }

            finalItems.Add(item);
        }

        var worktreeStamps = locations.Values
            .Select(l => new WorktreeStamp(
                l.WorktreeRoot,
                rootEntries.GetValueOrDefault(l.WorktreeRoot, -1),
                FreshnessChecker.WriteTime(Path.Combine(l.GitDir, "HEAD")),
                FreshnessChecker.WriteTime(Path.Combine(l.GitDir, "index"))))
            .ToList();

        var folderStamps = _config.Catalog
            .Select(e => e.Path)
            .Distinct(PathUtil.Comparer)
            .Select(p => new FolderStamp(p, FreshnessChecker.WriteTime(p), null))
            .Concat(locations.Values
                .Select(l => l.CommonDir)
                .Distinct(PathUtil.Comparer)
                .Select(c => new FolderStamp(Path.Combine(c, "worktrees"), FreshnessChecker.WriteTime(Path.Combine(c, "worktrees")), c)))
            .ToList();

        return new IndexSnapshot(finalItems, locations, worktreeStamps, folderStamps, DateTime.UtcNow, Fingerprint);
    }
}
