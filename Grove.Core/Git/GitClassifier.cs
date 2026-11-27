using System.Collections.Concurrent;

namespace Grove.Core.Git;

/// <summary>
/// Works out which repo, worktree and branch a folder belongs to by walking up to the nearest
/// <c>.git</c> and reading git's files directly. Results are cached per worktree root, and every
/// folder visited on the way up remembers its root, so classifying thousands of files costs a
/// handful of file reads per worktree. Thread-safe.
/// </summary>
public sealed class GitClassifier
{
    private const string ModulesSegment = @"\modules\";

    private readonly ConcurrentDictionary<string, string?> _rootOfFolder = new(PathUtil.Comparer);
    private readonly ConcurrentDictionary<string, GitLocation?> _locations = new(PathUtil.Comparer);
    private readonly ConcurrentDictionary<string, bool> _bareCommonDirs = new(PathUtil.Comparer);

    /// <summary>Classifies the folder <paramref name="directory"/> (for a file, pass its folder). Null means "no git".</summary>
    public GitLocation? Classify(string directory)
    {
        var root = FindWorktreeRoot(PathUtil.Normalize(directory));
        return root is null ? null : ClassifyRoot(root);
    }

    /// <summary>Classifies a folder known to contain a <c>.git</c> entry. Null if it is broken.</summary>
    public GitLocation? ClassifyRoot(string worktreeRoot) =>
        _locations.GetOrAdd(PathUtil.Normalize(worktreeRoot), Load);

    /// <summary>Re-reads HEAD for a worktree whose branch may have changed and returns the updated location.</summary>
    public GitLocation? Refresh(string worktreeRoot)
    {
        var root = PathUtil.Normalize(worktreeRoot);
        var location = Load(root);
        _locations[root] = location;
        return location;
    }

    /// <summary>Forgets everything cached, e.g. before a full rescan.</summary>
    public void Clear()
    {
        _rootOfFolder.Clear();
        _locations.Clear();
        _bareCommonDirs.Clear();
    }

    /// <summary>True if <paramref name="directory"/> itself contains a <c>.git</c> file or folder.</summary>
    public static bool HasDotGit(string directory)
    {
        var dotGit = Path.Combine(directory, ".git");
        return Directory.Exists(dotGit) || File.Exists(dotGit);
    }

    private string? FindWorktreeRoot(string directory)
    {
        var visited = new List<string>();
        string? root = null;
        for (var current = directory; current is not null; current = Path.GetDirectoryName(current))
        {
            if (_rootOfFolder.TryGetValue(current, out root))
            {
                break;
            }

            visited.Add(current);
            if (HasDotGit(current))
            {
                root = current;
                break;
            }
        }

        foreach (var folder in visited)
        {
            _rootOfFolder[folder] = root;
        }

        return root;
    }

    private GitLocation? Load(string root)
    {
        var dotGit = Path.Combine(root, ".git");
        string gitDir;
        string commonDir;
        var linked = false;

        if (Directory.Exists(dotGit))
        {
            gitDir = commonDir = dotGit;
        }
        else
        {
            var target = GitFiles.ReadGitFile(dotGit);
            if (target is null || !Directory.Exists(target))
            {
                return null;
            }

            gitDir = target;
            var common = GitFiles.ReadCommonDir(target);
            linked = common is not null;
            commonDir = common ?? target;
        }

        var (branch, sha) = GitFiles.ReadHead(gitDir);
        var superGitDir = FindSuperprojectGitDir(commonDir);
        var kind = linked ? WorktreeKind.Linked : WorktreeKind.Main;

        // A bare repo has no main checkout; treat its worktree on the bare repo's HEAD branch as "main".
        if (linked && branch is not null && IsBare(commonDir) && GitFiles.ReadHead(commonDir).Branch == branch)
        {
            kind = WorktreeKind.Main;
        }

        string? parentRepo = null;
        if (superGitDir is not null)
        {
            parentRepo = Path.GetDirectoryName(root) is { } parentFolder ? Classify(parentFolder)?.RepoName : null;
            parentRepo ??= RepoNameFromCommonDir(superGitDir);
        }

        var repoName = superGitDir is not null ? Path.GetFileName(commonDir) : RepoNameFromCommonDir(commonDir);
        return new GitLocation(root, gitDir, commonDir, repoName, kind, branch, sha, parentRepo);
    }

    private bool IsBare(string commonDir) =>
        _bareCommonDirs.GetOrAdd(commonDir, dir => GitFiles.ReadCoreConfig(dir).Bare);

    /// <summary>For a git dir like <c>X\modules\lib</c> where X is a git dir, returns X (the superproject's git dir).</summary>
    private static string? FindSuperprojectGitDir(string gitDir)
    {
        var index = gitDir.LastIndexOf(ModulesSegment, StringComparison.OrdinalIgnoreCase);
        while (index > 0)
        {
            var prefix = gitDir[..index];
            if (File.Exists(Path.Combine(prefix, "HEAD"))
                && (File.Exists(Path.Combine(prefix, "config")) || File.Exists(Path.Combine(prefix, "commondir"))))
            {
                return prefix;
            }

            index = gitDir.LastIndexOf(ModulesSegment, index - 1, StringComparison.OrdinalIgnoreCase);
        }

        return null;
    }

    /// <summary>"D:\src\foo\.git" → "foo"; "D:\src\foo.git" → "foo"; "D:\src\foo\.bare" → "foo".</summary>
    internal static string RepoNameFromCommonDir(string commonDir)
    {
        // A linked worktree's git dir of the superproject (…\.git\worktrees\x) still names the repo by …\.git.
        var worktreesIndex = commonDir.LastIndexOf(@"\.git\worktrees\", StringComparison.OrdinalIgnoreCase);
        if (worktreesIndex > 0)
        {
            commonDir = commonDir[..(worktreesIndex + 5)];
        }

        var name = Path.GetFileName(commonDir);
        if (name.StartsWith('.'))
        {
            return Path.GetFileName(Path.GetDirectoryName(commonDir)) ?? name;
        }

        return name.EndsWith(".git", StringComparison.OrdinalIgnoreCase) && name.Length > 4 ? name[..^4] : name;
    }
}
