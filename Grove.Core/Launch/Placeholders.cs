using System.Text;
using System.Text.RegularExpressions;

namespace Grove.Core.Launch;

/// <summary>Expands {path}, {dir}, {worktree}, {name}, {repo} and {branch} in open-with rules.</summary>
public static partial class Placeholders
{
    /// <summary>Replaces known placeholders (case-insensitive) with raw values; unknown ones are left alone.</summary>
    public static string Expand(string template, LaunchContext context) =>
        Placeholder().Replace(template, match => match.Groups[1].Value.ToLowerInvariant() switch
        {
            "path" => context.Path,
            "dir" => context.Dir,
            "worktree" => context.Worktree,
            "name" => context.Name,
            "repo" => context.Repo,
            "branch" => context.Branch,
            _ => match.Value,
        });

    [GeneratedRegex(@"\{(path|dir|worktree|name|repo|branch)\}", RegexOptions.IgnoreCase)]
    private static partial Regex Placeholder();
}

/// <summary>Windows command-line quoting (the rules CommandLineToArgvW and the C runtime use).</summary>
public static class CommandLine
{
    /// <summary>Wraps <paramref name="argument"/> in quotes, escaping quotes and the backslashes before them.</summary>
    public static string Quote(string argument)
    {
        var result = new StringBuilder(argument.Length + 2).Append('"');
        var backslashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            if (c == '"')
            {
                result.Append('\\', (backslashes * 2) + 1).Append('"');
            }
            else
            {
                result.Append('\\', backslashes).Append(c);
            }

            backslashes = 0;
        }

        return result.Append('\\', backslashes * 2).Append('"').ToString();
    }
}
