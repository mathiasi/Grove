// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Grove.Commands;
using Grove.Pages;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Grove;

public partial class GroveCommandsProvider : CommandProvider
{
    private readonly GroveContext _context;
    private readonly ICommandItem[] _commands;

    public GroveCommandsProvider()
    {
        DisplayName = "Grove";
        Id = "Grove";
        Icon = Icons.Grove;

        _context = new GroveContext();
        Settings = _context.Settings.Settings;

        var factory = new ItemFactory(_context);
        var editCatalog = new EditCatalogCommand(_context);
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

    public override void Dispose()
    {
        _context.Dispose();
        base.Dispose();
        System.GC.SuppressFinalize(this);
    }
}
