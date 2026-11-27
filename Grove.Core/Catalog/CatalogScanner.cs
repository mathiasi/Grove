using System.Diagnostics;
using System.IO.Enumeration;
using Grove.Core.Config;
using Grove.Core.Git;

namespace Grove.Core.Catalog;

public enum ItemKind
{
    File,
    Folder,
}

/// <summary>A file or folder the catalog matched.</summary>
/// <param name="Path">Full path.</param>
/// <param name="Kind">File or folder.</param>
/// <param name="LastWriteUtc">Last-modified time.</param>
/// <param name="EntryIndex">Index of the catalog entry that found it.</param>
/// <param name="WorktreeRoot">Nearest worktree root above it (or itself), or null if it is not in git.</param>
public sealed record FoundItem(string Path, ItemKind Kind, DateTime LastWriteUtc, int EntryIndex, string? WorktreeRoot);

/// <summary>A worktree root the scan walked, with the catalog entry whose patterns were applied to it.</summary>
public sealed record FoundRoot(string Path, int EntryIndex);

public sealed class ScanResult
{
    internal Dictionary<string, FoundItem> ItemsByPath { get; } = new(PathUtil.Comparer);

    internal Dictionary<string, FoundRoot> RootsByPath { get; } = new(PathUtil.Comparer);

    public IReadOnlyCollection<FoundItem> Items => ItemsByPath.Values;

    /// <summary>Every worktree root (main or linked) that was walked.</summary>
    public IReadOnlyCollection<FoundRoot> Roots => RootsByPath.Values;

    /// <summary>Catalog paths that did not exist (e.g. a disconnected drive).</summary>
    public List<string> MissingPaths { get; } = [];

    public int DirectoriesVisited { get; internal set; }

    public TimeSpan Elapsed { get; internal set; }
}

/// <summary>
/// Walks catalog folders and collects matching files and folders. The depth count restarts at every
/// worktree root, and every worktree of every repo found is walked too, even outside the catalog folders.
/// </summary>
public sealed class CatalogScanner
{
    private const int EnumerationBufferSize = 16 * 1024;

    private static readonly EnumerationOptions Options = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = 0, // keep hidden folders such as .claude (and see .git)
        BufferSize = EnumerationBufferSize,
        ReturnSpecialDirectories = false,
    };

    private readonly GitClassifier _classifier;
    private readonly HashSet<string> _skipNames;
    private readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> _skipLookup;

    public CatalogScanner(GitClassifier classifier, IEnumerable<string> skipFolderNames)
    {
        _classifier = classifier;
        _skipNames = new HashSet<string>(skipFolderNames, StringComparer.OrdinalIgnoreCase) { ".git" };
        _skipLookup = _skipNames.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    /// <summary>Scans every catalog entry and all worktrees of the repos found.</summary>
    public ScanResult Scan(IReadOnlyList<CatalogEntry> entries, CancellationToken cancellationToken = default)
    {
        var result = new ScanResult();
        var stopwatch = Stopwatch.StartNew();
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (!Directory.Exists(entry.Path))
            {
                result.MissingPaths.Add(entry.Path);
                continue;
            }

            var walk = new EntryWalk(this, entry, i, result, cancellationToken);
            var startRoot = GitClassifier.HasDotGit(entry.Path) ? null : _classifier.Classify(entry.Path)?.WorktreeRoot;
            walk.Walk(entry.Path, Directory.GetLastWriteTimeUtc(entry.Path), entry.Depth, startRoot, isStart: true);
            walk.ExpandWorktrees();
        }

        result.Elapsed = stopwatch.Elapsed;
        return result;
    }

    /// <summary>Re-walks one worktree with an entry's patterns and depth (for incremental refreshes).</summary>
    public ScanResult ScanWorktree(string worktreeRoot, CatalogEntry entry, int entryIndex, CancellationToken cancellationToken = default)
    {
        var result = new ScanResult();
        var stopwatch = Stopwatch.StartNew();
        var root = PathUtil.Normalize(worktreeRoot);
        if (Directory.Exists(root))
        {
            var walk = new EntryWalk(this, entry, entryIndex, result, cancellationToken);
            walk.Walk(root, Directory.GetLastWriteTimeUtc(root), entry.Depth, root, isStart: true);
        }
        else
        {
            result.MissingPaths.Add(root);
        }

        result.Elapsed = stopwatch.Elapsed;
        return result;
    }

    private readonly record struct Child(string Name, bool IsDirectory, DateTime LastWriteUtc);

    /// <summary>State for walking one catalog entry.</summary>
    private sealed class EntryWalk
    {
        private readonly CatalogScanner _scanner;
        private readonly CatalogEntry _entry;
        private readonly int _entryIndex;
        private readonly PatternList _patterns;
        private readonly ScanResult _result;
        private readonly CancellationToken _cancellationToken;
        private readonly HashSet<string> _walkedRoots = new(PathUtil.Comparer);
        private readonly Queue<string> _rootsToExpand = new();

        public EntryWalk(CatalogScanner scanner, CatalogEntry entry, int entryIndex, ScanResult result, CancellationToken cancellationToken)
        {
            _scanner = scanner;
            _entry = entry;
            _entryIndex = entryIndex;
            _patterns = PatternList.Parse(entry.Patterns);
            _result = result;
            _cancellationToken = cancellationToken;
        }

        public void Walk(string directory, DateTime lastWriteUtc, int levelsLeft, string? worktreeRoot, bool isStart)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            _result.DirectoriesVisited++;

            var children = ReadChildren(directory, out var hasDotGit);
            if (hasDotGit)
            {
                if (!_walkedRoots.Add(directory))
                {
                    return; // already walked for this entry (reached both by recursion and via worktree list)
                }

                worktreeRoot = directory;
                levelsLeft = _entry.Depth;
                _result.RootsByPath.TryAdd(directory, new FoundRoot(directory, _entryIndex));
                _rootsToExpand.Enqueue(directory);
                if (_entry.Folders != FolderResults.None)
                {
                    Add(directory, ItemKind.Folder, lastWriteUtc, worktreeRoot);
                }
            }
            else if (_entry.Folders == FolderResults.All && !isStart)
            {
                Add(directory, ItemKind.Folder, lastWriteUtc, worktreeRoot);
            }

            foreach (var child in children)
            {
                if (!child.IsDirectory)
                {
                    Add(Path.Combine(directory, child.Name), ItemKind.File, child.LastWriteUtc, worktreeRoot);
                }
            }

            if (levelsLeft <= 0)
            {
                return;
            }

            foreach (var child in children)
            {
                if (child.IsDirectory)
                {
                    var path = Path.Combine(directory, child.Name);
                    if (!IsExcluded(path))
                    {
                        Walk(path, child.LastWriteUtc, levelsLeft - 1, worktreeRoot, isStart: false);
                    }
                }
            }
        }

        /// <summary>Walks every worktree of every repo found so far that has not been walked yet.</summary>
        public void ExpandWorktrees()
        {
            var expandedRepos = new HashSet<string>(PathUtil.Comparer);
            while (_rootsToExpand.TryDequeue(out var root))
            {
                var location = _scanner._classifier.ClassifyRoot(root);
                if (location is null || !expandedRepos.Add(location.CommonDir))
                {
                    continue;
                }

                foreach (var worktree in WorktreeEnumerator.List(location.CommonDir))
                {
                    if (_walkedRoots.Contains(worktree.Root) || IsExcluded(worktree.Root) || !Directory.Exists(worktree.Root))
                    {
                        continue;
                    }

                    Walk(worktree.Root, Directory.GetLastWriteTimeUtc(worktree.Root), _entry.Depth, worktree.Root, isStart: true);
                }
            }
        }

        private List<Child> ReadChildren(string directory, out bool hasDotGit)
        {
            var patterns = _patterns;
            var skip = _scanner._skipLookup;
            var sawDotGit = false;
            var children = new List<Child>();
            try
            {
                var enumerable = new FileSystemEnumerable<Child>(
                    directory,
                    static (ref FileSystemEntry e) => new Child(e.FileName.ToString(), e.IsDirectory, e.LastWriteTimeUtc.UtcDateTime),
                    Options)
                {
                    ShouldIncludePredicate = (ref FileSystemEntry e) =>
                    {
                        var name = e.FileName;
                        if (name.Equals(".git", StringComparison.OrdinalIgnoreCase))
                        {
                            sawDotGit = true;
                            return false;
                        }

                        if (e.IsDirectory)
                        {
                            return (e.Attributes & FileAttributes.ReparsePoint) == 0 && !skip.Contains(name);
                        }

                        return patterns.Matches(name);
                    },
                };

                children.AddRange(enumerable);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Folder vanished or is unreadable; treat as empty.
            }

            hasDotGit = sawDotGit;
            return children;
        }

        private bool IsExcluded(string path)
        {
            foreach (var excluded in _entry.Exclude)
            {
                if (PathUtil.IsSameOrUnder(path, excluded))
                {
                    return true;
                }
            }

            return false;
        }

        private void Add(string path, ItemKind kind, DateTime lastWriteUtc, string? worktreeRoot) =>
            _result.ItemsByPath.TryAdd(path, new FoundItem(path, kind, lastWriteUtc, _entryIndex, worktreeRoot));
    }
}
