using System;
using System.Collections.Generic;
using Grove.Commands;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Grove.Pages;

/// <summary>
/// The main Grove page. Filtering happens in memory on every keystroke (the host does no filtering
/// for a dynamic list page); the disk is only touched by the index's background thread.
/// </summary>
internal sealed partial class SearchPage : DynamicListPage
{
    private readonly GroveContext _context;
    private readonly ItemFactory _factory;
    private readonly ICommand _editCatalog;
    private readonly object _gate = new();
    private IListItem[] _items = [];
    private string _query = string.Empty;

    public SearchPage(GroveContext context, ItemFactory factory, ICommand editCatalog)
    {
        _context = context;
        _factory = factory;
        _editCatalog = editCatalog;
        Id = "grove.search";
        Name = "Search";
        Title = "Grove";
        Icon = Icons.Grove;
        PlaceholderText = "Search files, repos, worktrees and branches (e.g. \"foo feature-x\")";
        ShowDetails = false;

        _context.Index.Changed += (_, _) => Update();
        _context.Index.History.Changed += (_, _) => Update(); // launched items move to the top right away
        _context.EnvironmentChanged += (_, _) => Update();
        Update();
    }

    public override void UpdateSearchText(string oldSearch, string newSearch)
    {
        lock (_gate)
        {
            _query = newSearch ?? string.Empty;
        }

        Update();
    }

    public override IListItem[] GetItems()
    {
        // Opening the page (or the host re-reading it) triggers a throttled, background freshness check.
        _context.Index.OnPageOpened();
        lock (_gate)
        {
            return _items;
        }
    }

    private void Update()
    {
        var index = _context.Index;
        var search = index.Search;
        string query;
        lock (_gate)
        {
            query = _query;
        }

        var results = search.Search(query, index.History);
        var items = new List<IListItem>(results.Count + 2);
        if (index.ConfigProblems.Count > 0)
        {
            items.Add(new ListItem(_editCatalog)
            {
                Title = "grove.json has a problem",
                Subtitle = string.Join("  ·  ", index.ConfigProblems),
                Icon = Icons.Warning,
                Tags = [new Tag("Enter to edit")],
            });
        }

        if (index.LastError is { } error)
        {
            items.Add(new ListItem(new NoOpCommand()) { Title = "The last index refresh failed", Subtitle = error, Icon = Icons.Warning });
        }

        items.AddRange(_factory.Create(search, results));

        IsLoading = index.IsRefreshing;
        EmptyContent = new CommandItem(new NoOpCommand())
        {
            Title = search.Snapshot.IsEmpty
                ? "Building the Grove index…"
                : string.IsNullOrWhiteSpace(query) ? "Nothing indexed yet" : $"No matches for \"{query}\"",
            Subtitle = search.Snapshot.IsEmpty
                ? "The first scan runs in the background and is cached for next time."
                : "Grove searches file names, repos, worktrees, branches and folders.",
            Icon = Icons.Grove,
        };

        lock (_gate)
        {
            _items = [.. items];
        }

        RaiseItemsChanged(_items.Length);
    }
}
