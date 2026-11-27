using System.IO.Enumeration;

namespace Grove.Core.Config;

/// <summary>Parses and matches ';'- or ','-separated file patterns such as "*.sln; *.slnx".</summary>
public sealed class PatternList
{
    private static readonly char[] Separators = [';', ','];

    private PatternList(string[] patterns) => Patterns = patterns;

    public IReadOnlyList<string> Patterns { get; }

    public bool IsEmpty => Patterns.Count == 0;

    public static PatternList Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new PatternList([]);
        }

        var parts = text.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return new PatternList(parts);
    }

    /// <summary>True if <paramref name="fileName"/> (a name, not a path) matches any pattern, ignoring case.</summary>
    public bool Matches(ReadOnlySpan<char> fileName)
    {
        foreach (var pattern in Patterns)
        {
            if (FileSystemName.MatchesSimpleExpression(pattern, fileName, ignoreCase: true))
            {
                return true;
            }
        }

        return false;
    }
}
