namespace Grove.Core.Git;

/// <summary>Low-level readers for the files git keeps in a git dir. Never spawns git.</summary>
public static class GitFiles
{
    private const string RefPrefix = "ref:";
    private const string HeadsPrefix = "refs/heads/";

    /// <summary>Reads <c>&lt;gitDir&gt;\HEAD</c>: the branch, or the short commit id when detached.</summary>
    public static (string? Branch, string? DetachedSha) ReadHead(string gitDir)
    {
        var head = TryReadFirstLine(Path.Combine(gitDir, "HEAD"));
        if (head is null)
        {
            return (null, "unknown");
        }

        if (head.StartsWith(RefPrefix, StringComparison.Ordinal))
        {
            var reference = head[RefPrefix.Length..].Trim();
            return (reference.StartsWith(HeadsPrefix, StringComparison.Ordinal) ? reference[HeadsPrefix.Length..] : reference, null);
        }

        return (null, head.Length > 7 ? head[..7] : head);
    }

    /// <summary>
    /// Reads the <c>gitdir:</c> line of a <c>.git</c> file and resolves it against the folder holding that file.
    /// </summary>
    public static string? ReadGitFile(string dotGitFile)
    {
        var line = TryReadFirstLine(dotGitFile);
        const string prefix = "gitdir:";
        if (line is null || !line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return PathUtil.Resolve(Path.GetDirectoryName(dotGitFile)!, line[prefix.Length..]);
    }

    /// <summary>For a linked worktree's git dir, the common git dir named by its <c>commondir</c> file.</summary>
    public static string? ReadCommonDir(string gitDir)
    {
        var line = TryReadFirstLine(Path.Combine(gitDir, "commondir"));
        return line is null ? null : PathUtil.Resolve(gitDir, line);
    }

    /// <summary>The <c>[core] bare</c> and <c>[core] worktree</c> settings from a git dir's <c>config</c> file.</summary>
    public static (bool Bare, string? Worktree) ReadCoreConfig(string gitDir)
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines(Path.Combine(gitDir, "config"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, null);
        }

        var inCore = false;
        var bare = false;
        string? worktree = null;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                inCore = line.Equals("[core]", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inCore)
            {
                continue;
            }

            var eq = line.IndexOf('=', StringComparison.Ordinal);
            if (eq < 0)
            {
                continue;
            }

            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim().Trim('"');
            if (key.Equals("bare", StringComparison.OrdinalIgnoreCase))
            {
                bare = value.Equals("true", StringComparison.OrdinalIgnoreCase);
            }
            else if (key.Equals("worktree", StringComparison.OrdinalIgnoreCase))
            {
                worktree = PathUtil.Resolve(gitDir, value);
            }
        }

        return (bare, worktree);
    }

    internal static string? TryReadFirstLine(string path)
    {
        try
        {
            using var reader = new StreamReader(path);
            return reader.ReadLine()?.Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
