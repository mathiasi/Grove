namespace Grove.Core.Git;

/// <summary>A checkout of a repo, as listed by <see cref="WorktreeEnumerator"/>.</summary>
/// <param name="Root">The worktree folder.</param>
/// <param name="IsMainCheckout">True for the repo's main working tree (never true for bare repos).</param>
/// <param name="IsLocked">True if <c>git worktree lock</c> was used on it.</param>
public sealed record WorktreeInfo(string Root, bool IsMainCheckout, bool IsLocked);

/// <summary>
/// Lists a repo's worktrees by reading <c>&lt;commondir&gt;\worktrees\*\gitdir</c> directly, which is
/// what <c>git worktree list</c> reads too. Prunable (missing) worktrees are skipped.
/// </summary>
public static class WorktreeEnumerator
{
    public static IReadOnlyList<WorktreeInfo> List(string commonDir)
    {
        var result = new List<WorktreeInfo>();
        var main = MainCheckout(commonDir);
        if (main is not null)
        {
            result.Add(new WorktreeInfo(main, IsMainCheckout: true, IsLocked: false));
        }

        var adminRoot = Path.Combine(commonDir, "worktrees");
        if (!Directory.Exists(adminRoot))
        {
            return result;
        }

        IEnumerable<string> adminDirs;
        try
        {
            adminDirs = Directory.EnumerateDirectories(adminRoot).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return result;
        }

        foreach (var adminDir in adminDirs)
        {
            // worktrees/<name>/gitdir holds the path of the worktree's .git file, absolute or
            // (with worktree.useRelativePaths) relative to worktrees/<name>.
            var line = GitFiles.TryReadFirstLine(Path.Combine(adminDir, "gitdir"));
            if (string.IsNullOrEmpty(line))
            {
                continue;
            }

            var dotGit = PathUtil.Resolve(adminDir, line);
            if (!File.Exists(dotGit))
            {
                continue; // prunable: the worktree folder was deleted without "git worktree remove"
            }

            var root = Path.GetDirectoryName(dotGit)!;
            var locked = File.Exists(Path.Combine(adminDir, "locked"));
            result.Add(new WorktreeInfo(PathUtil.Normalize(root), IsMainCheckout: false, locked));
        }

        return result;
    }

    /// <summary>The main working tree of a non-bare repo, or null for a bare repo.</summary>
    internal static string? MainCheckout(string commonDir)
    {
        var (bare, worktree) = GitFiles.ReadCoreConfig(commonDir);
        if (bare)
        {
            return null;
        }

        if (worktree is not null)
        {
            return Directory.Exists(worktree) ? worktree : null;
        }

        return Path.GetFileName(commonDir).Equals(".git", StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(commonDir)
            : null;
    }
}
