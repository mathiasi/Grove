using System.Collections.Generic;
using System.Linq;
using Grove.Commands;
using Grove.Core.Config;
using Grove.Core.Launch;
using Grove.Core.Search;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Grove;

/// <summary>
/// Turns <see cref="ItemView"/>s into Command Palette list items, and keeps them so the same objects
/// are returned between keystrokes. The cache is dropped when the snapshot, rules or tools change.
/// </summary>
internal sealed class ItemFactory
{
    private static readonly OptionalColor MainColor = ColorHelpers.FromRgb(0x10, 0x7C, 0x10);
    private static readonly OptionalColor WorktreeColor = ColorHelpers.FromRgb(0x00, 0x78, 0xD4);

    private readonly GroveContext _context;
    private readonly object _gate = new();
    private Dictionary<ItemView, ListItem> _cache = [];
    private SearchIndex? _cachedFor;
    private GroveConfig? _cachedConfig;

    public ItemFactory(GroveContext context)
    {
        _context = context;
        _context.EnvironmentChanged += (_, _) => Clear();
    }

    public void Clear()
    {
        lock (_gate)
        {
            _cache = [];
            _cachedFor = null;
        }
    }

    public IListItem[] Create(SearchIndex index, IReadOnlyList<ItemView> views)
    {
        lock (_gate)
        {
            var config = _context.Index.Config;
            if (!ReferenceEquals(index, _cachedFor) || !ReferenceEquals(config, _cachedConfig))
            {
                _cache = [];
                _cachedFor = index;
                _cachedConfig = config;
            }

            var result = new IListItem[views.Count];
            for (var i = 0; i < views.Count; i++)
            {
                if (!_cache.TryGetValue(views[i], out var item))
                {
                    item = Build(views[i], config?.OpenWith ?? []);
                    _cache[views[i]] = item;
                }

                result[i] = item;
            }

            return result;
        }
    }

    /// <summary>A list item with a different title/subtitle (used inside a worktree, where the branch suffix is noise).</summary>
    public ListItem CreateWithText(ItemView view, string title, string subtitle, string? section = null)
    {
        var item = Build(view, _context.Index.Config?.OpenWith ?? []);
        item.Title = title;
        item.Subtitle = subtitle;
        if (section is not null)
        {
            item.Section = section;
        }

        return item;
    }

    /// <summary>Commands for a set of actions: the first is the default, the rest go in the context menu.</summary>
    public (ICommand Primary, IContextItem[] More) Commands(IReadOnlyList<LaunchAction> actions)
    {
        var history = _context.Index.History;
        var primary = ToCommand(actions[0], history);
        var more = actions.Skip(1).Select(a => (IContextItem)new CommandContextItem(ToCommand(a, history))).ToArray();
        return (primary, more);
    }

    public static ITag[] Tags(IReadOnlyList<string> texts, string locationTag) =>
        texts.Select(text => (ITag)new Tag(text)
        {
            Foreground = text == locationTag
                ? locationTag switch
                {
                    "main" => MainColor,
                    "worktree" => WorktreeColor,
                    _ => ColorHelpers.NoColor(),
                }
                : ColorHelpers.NoColor(),
            ToolTip = text == locationTag ? "Location" : "Branch",
        }).ToArray();

    private static ICommand ToCommand(LaunchAction action, Core.Index.LaunchHistory history) =>
        action.CopyText is { } text
            ? new CopyTextCommand(text) { Name = action.Name, Icon = Icons.ForAction(action) }
            : new LaunchCommand(action, history);

    private ListItem Build(ItemView view, IReadOnlyList<OpenWithRule> rules)
    {
        var actions = LaunchPlanner.Plan(LaunchContext.From(view.Item, view.Location), rules, _context.Environment);
        var (primary, more) = Commands(actions);
        return new ListItem(primary)
        {
            Title = view.Title,
            Subtitle = view.Subtitle,
            Icon = Icons.ForItem(view.Item.Path, view.Item.Kind),
            Tags = Tags(view.Tags, view.LocationTag),
            MoreCommands = more,
        };
    }
}
