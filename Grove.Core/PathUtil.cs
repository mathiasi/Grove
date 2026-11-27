namespace Grove.Core;

/// <summary>Path helpers. All paths Grove stores are full, normalized and compared case-insensitively.</summary>
public static class PathUtil
{
    public static StringComparer Comparer => StringComparer.OrdinalIgnoreCase;

    public static StringComparison Comparison => StringComparison.OrdinalIgnoreCase;

    /// <summary>Full path with '\' separators and no trailing separator (except for a drive root).</summary>
    public static string Normalize(string path)
    {
        var full = Path.GetFullPath(path.Replace('/', '\\'));
        return TrimTrailingSeparator(full);
    }

    /// <summary>Resolves <paramref name="path"/> against <paramref name="baseDirectory"/> if it is relative, then normalizes it.</summary>
    public static string Resolve(string baseDirectory, string path)
    {
        path = path.Trim().Replace('/', '\\');
        return Normalize(Path.IsPathFullyQualified(path) ? path : Path.Combine(baseDirectory, path));
    }

    /// <summary>True if <paramref name="path"/> equals <paramref name="folder"/> or lies below it.</summary>
    public static bool IsSameOrUnder(string path, string folder)
    {
        if (!path.StartsWith(folder, Comparison))
        {
            return false;
        }

        return path.Length == folder.Length
            || path[folder.Length] == '\\'
            || folder.EndsWith('\\');
    }

    private static string TrimTrailingSeparator(string path)
    {
        var root = Path.GetPathRoot(path);
        while (path.Length > (root?.Length ?? 0) && path.EndsWith('\\'))
        {
            path = path[..^1];
        }

        return path;
    }
}
