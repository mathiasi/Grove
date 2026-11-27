using Grove.Core.Git;

namespace Grove.Core.Index;

/// <summary>What changed on disk since a snapshot was built, as far as cheap timestamp checks can tell.</summary>
public sealed class FreshnessReport
{
    /// <summary>A catalog root's direct contents changed (e.g. a new clone): rebuild everything.</summary>
    public bool NeedsFullRebuild { get; set; }

    /// <summary>Worktrees whose HEAD changed (branch switch): reclassify.</summary>
    public List<string> HeadChanged { get; } = [];

    /// <summary>Worktrees whose git index changed (checkout, pull, commit): rescan their files.</summary>
    public List<string> ContentChanged { get; } = [];

    /// <summary>Worktrees that no longer exist.</summary>
    public List<string> Removed { get; } = [];

    /// <summary>New worktrees of known repos, with the catalog entry to scan them with.</summary>
    public List<(string Root, int EntryIndex)> Added { get; } = [];

    /// <summary>A watched folder changed without anything else to do; the snapshot just needs new stamps.</summary>
    public bool StampsOutdated { get; set; }

    public bool HasChanges =>
        NeedsFullRebuild || StampsOutdated || HeadChanged.Count > 0 || ContentChanged.Count > 0 || Removed.Count > 0 || Added.Count > 0;
}

/// <summary>
/// Compares a snapshot's stamps with the disk: one timestamp read per worktree HEAD, git index,
/// repo <c>worktrees</c> folder and catalog root. With ~400 worktrees that is a few milliseconds.
/// </summary>
public static class FreshnessChecker
{
    public static FreshnessReport Check(IndexSnapshot snapshot)
    {
        var report = new FreshnessReport();
        foreach (var stamp in snapshot.Worktrees)
        {
            if (!snapshot.Locations.TryGetValue(stamp.Root, out var location))
            {
                continue;
            }

            if (!GitClassifier.HasDotGit(stamp.Root))
            {
                report.Removed.Add(stamp.Root);
                continue;
            }

            if (WriteTime(Path.Combine(location.GitDir, "HEAD")) != stamp.HeadUtc)
            {
                report.HeadChanged.Add(stamp.Root);
            }

            if (WriteTime(Path.Combine(location.GitDir, "index")) != stamp.IndexUtc)
            {
                report.ContentChanged.Add(stamp.Root);
            }
        }

        foreach (var folder in snapshot.Folders)
        {
            if (WriteTime(folder.Path) == folder.WriteUtc)
            {
                continue;
            }

            if (folder.CommonDir is null)
            {
                report.NeedsFullRebuild = true;
                continue;
            }

            var entryIndex = snapshot.Worktrees
                .Where(w => snapshot.Locations.TryGetValue(w.Root, out var l) && PathUtil.Comparer.Equals(l.CommonDir, folder.CommonDir))
                .Select(w => w.EntryIndex)
                .DefaultIfEmpty(-1)
                .Max();
            foreach (var worktree in WorktreeEnumerator.List(folder.CommonDir))
            {
                if (!snapshot.Locations.ContainsKey(worktree.Root))
                {
                    report.Added.Add((worktree.Root, entryIndex));
                }
            }

            // Removals show up as missing .git above; either way the stamp must be refreshed.
            report.StampsOutdated = true;
        }

        return report;
    }

    /// <summary>Last-write time in UTC, or <see cref="DateTime.MinValue"/> if the path does not exist.</summary>
    internal static DateTime WriteTime(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                return File.GetLastWriteTimeUtc(path);
            }

            return Directory.Exists(path) ? Directory.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }
}
