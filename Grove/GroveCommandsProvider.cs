// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Threading;
using Grove.Commands;
using Grove.Fallbacks;
using Grove.Pages;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Grove;

public partial class GroveCommandsProvider : CommandProvider
{
    private readonly GroveContext _context;
    private readonly ICommandItem[] _commands;
    private readonly IFallbackCommandItem[] _fallbacks;
    private int _fallbackRequests;

    public GroveCommandsProvider()
    {
        DisplayName = "Grove";
        Id = "Grove";
        Icon = Icons.Grove;

        _context = new GroveContext();
        Settings = _context.Settings.Settings;

        var factory = new ItemFactory(_context);
        var editCatalog = new EditCatalogCommand(_context);
        var fallbackSearch = new FallbackSearch(_context);
        _fallbacks = new IFallbackCommandItem[FallbackSearch.Rows];
        for (var rank = 0; rank < FallbackSearch.Rows; rank++)
        {
            _fallbacks[rank] = new GroveFallbackItem(factory, fallbackSearch, rank);
        }

        _commands =
        [
            new CommandItem(new SearchPage(_context, factory, editCatalog))
            {
                Title = "Grove",
                Subtitle = "Find files across repos, worktrees and branches",
            },
            new CommandItem(new BrowseReposPage(_context, factory))
            {
                Title = "Grove: Browse by repo",
                Subtitle = "Repos → worktrees → files",
            },
            new CommandItem(new RefreshCommand(_context))
            {
                Title = "Grove: Refresh index",
                Subtitle = "Rescan the catalog folders in the background",
            },
            new CommandItem(editCatalog)
            {
                Title = "Grove: Edit catalog",
                Subtitle = _context.Index.ConfigPath,
            },
        ];
    }

    public override ICommandItem[] TopLevelCommands() => _commands;

    /// <summary>Grove's best matches as rows in Command Palette's main search box.</summary>
    public override IFallbackCommandItem[] FallbackCommands()
    {
        Core.GroveLog.Write($"Command Palette requested the main-box rows (request {Interlocked.Increment(ref _fallbackRequests)})");
        return _fallbacks;
    }

    public override void Dispose()
    {
        _context.Dispose();
        base.Dispose();
        System.GC.SuppressFinalize(this);
    }
}
