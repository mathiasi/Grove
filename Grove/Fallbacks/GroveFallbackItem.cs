using System;
using System.Collections.Generic;
using Grove.Core.Search;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Grove.Fallbacks;

/// <summary>
/// The search for Command Palette's main box, shared by the fallback rows so each keystroke searches
/// once. Only items whose file name matches a query word qualify; a match on a folder alone would
/// put Grove rows under almost everything typed there.
/// </summary>
internal sealed class FallbackSearch
{
    public const int Rows = 3;
    private const int MinimumQueryLength = 2;

    private readonly GroveContext _context;
    private readonly object _gate = new();
    private string? _lastQuery;
    private SearchIndex? _lastIndex;
    private long _lastHistoryVersion = -1;
    private IReadOnlyList<ItemView> _lastResults = [];

    public FallbackSearch(GroveContext context) => _context = context;

    public (SearchIndex Index, IReadOnlyList<ItemView> Results) For(string? query)
    {
        query = query?.Trim() ?? string.Empty;
        var index = _context.Index.Search;
        var history = _context.Index.History;
        lock (_gate)
        {
            if (query == _lastQuery && ReferenceEquals(index, _lastIndex) && history.Version == _lastHistoryVersion)
            {
                return (index, _lastResults);
            }

            _lastQuery = query;
            _lastIndex = index;
            _lastHistoryVersion = history.Version;
            if (query.Length < MinimumQueryLength)
            {
                _lastResults = [];
            }
            else
            {
                // Typing in the main box counts as using Grove: run the throttled freshness check.
                _context.Index.OnPageOpened();
                _lastResults = index.Search(query, history, Rows, requireNameMatch: true);
            }

            return (index, _lastResults);
        }
    }
}

/// <summary>
/// One row of Grove results in Command Palette's main search box (rank 0 = best match). It shows the
/// same title, subtitle, icon, default action and context menu as on the Grove page, and hides itself
/// (empty title) when there is no match at its rank.
/// </summary>
internal sealed partial class GroveFallbackItem : FallbackCommandItem
{
    private static readonly string[] RankNames = ["best", "2nd", "3rd", "4th", "5th"];

    private readonly ItemFactory _factory;
    private readonly FallbackSearch _search;
    private readonly int _rank;
    private readonly object _gate = new();

    public GroveFallbackItem(ItemFactory factory, FallbackSearch search, int rank)
        : base(new NoOpCommand(), $"Grove: {RankNames[Math.Min(rank, RankNames.Length - 1)]} match", $"grove.fallback.{rank + 1}")
    {
        _factory = factory;
        _search = search;
        _rank = rank;
        Title = string.Empty;
        Icon = Icons.Grove;
    }

    public override void UpdateQuery(string query)
    {
        var (index, results) = _search.For(query);
        lock (_gate)
        {
            if (_rank >= results.Count)
            {
                Title = string.Empty; // hidden
                Subtitle = string.Empty;
                return;
            }

            if (_factory.Create(index, [results[_rank]])[0] is not ListItem item)
            {
                Title = string.Empty;
                return;
            }

            // Title last: the row becomes visible only once its command and details are in place.
            Command = item.Command;
            MoreCommands = item.MoreCommands;
            Icon = item.Icon ?? Icons.Grove;
            Subtitle = item.Subtitle;
            Title = item.Title;
        }
    }
}
