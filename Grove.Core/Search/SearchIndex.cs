using Grove.Core.Index;

namespace Grove.Core.Search;

/// <summary>
/// In-memory search over a snapshot. Every whitespace-separated token must appear in the item's
/// name, repo, worktree, branch or folder path, so "foo feature-x" finds Foo.sln in the feature-x
/// worktree. Never touches the disk.
/// </summary>
public sealed class SearchIndex
{
    public const int DefaultMaxResults = 200;

    public SearchIndex(IndexSnapshot snapshot)
    {
        Snapshot = snapshot;
        Views = ItemPresenter.Present(snapshot);
    }

    public static SearchIndex Empty { get; } = new(IndexSnapshot.Empty);

    public IndexSnapshot Snapshot { get; }

    public IReadOnlyList<ItemView> Views { get; }

    /// <summary>
    /// Matching items: most recently launched through Grove first, then (among the rest) items whose
    /// file name contains a query token, then most recently modified.
    /// </summary>
    /// <param name="query">Whitespace-separated tokens.</param>
    /// <param name="history">Launch history for ordering, or null.</param>
    /// <param name="maxResults">Cap on the number of results.</param>
    /// <param name="requireNameMatch">
    /// Only return items whose file name contains at least one token (used for Command Palette's main
    /// search box, where a match on some folder in the path alone would be noise).
    /// </param>
    public IReadOnlyList<ItemView> Search(string? query, LaunchHistory? history = null, int maxResults = DefaultMaxResults, bool requireNameMatch = false)
    {
        var tokens = Tokenize(query);
        IEnumerable<ItemView> matches = tokens.Length == 0
            ? Views
            : Views.Where(v => Array.TrueForAll(tokens, t => v.Haystack.Contains(t, StringComparison.Ordinal)));
        if (requireNameMatch)
        {
            matches = tokens.Length == 0
                ? []
                : matches.Where(v => Array.Exists(tokens, t => v.NameLower.Contains(t, StringComparison.Ordinal)));
        }

        return matches
            .Select(v => (View: v, Launched: history?.LastLaunched(v.Item.Path) ?? DateTime.MinValue))
            .OrderByDescending(x => x.Launched)
            .ThenByDescending(x => tokens.Length > 0 && Array.Exists(tokens, t => x.View.NameLower.Contains(t, StringComparison.Ordinal)))
            .ThenByDescending(x => x.View.Item.LastWriteUtc)
            .ThenBy(x => x.View.Title, StringComparer.OrdinalIgnoreCase)
            .Take(maxResults)
            .Select(x => x.View)
            .ToList();
    }

    internal static string[] Tokenize(string? query) =>
        string.IsNullOrWhiteSpace(query)
            ? []
            : query.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
}
