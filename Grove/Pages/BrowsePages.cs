using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Grove.Core;
using Grove.Core.Catalog;
using Grove.Core.Git;
using Grove.Core.Index;
using Grove.Core.Launch;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Grove.Pages;

/// <summary>Browse by repo: repo → its worktrees → the files in each, plus a "Not in git" group.</summary>
internal sealed partial class BrowseReposPage : ListPage
{
    private readonly GroveContext _context;
    private readonly ItemFactory _factory;

    public BrowseReposPage(GroveContext context, ItemFactory factory)
    {
        _context = context;
        _factory = factory;
        Id = "grove.browse";
        Name = "Browse";
        Title = "Grove: Browse by repo";
        Icon = Icons.Repo;
        PlaceholderText = "Filter repos";
        _context.Index.Changed += (_, _) => RaiseItemsChanged();
    }

    public override IListItem[] GetItems()
    {
        _context.Index.OnPageOpened();
        var snapshot = _context.Index.Search.Snapshot;
        var itemCounts = snapshot.Items
            .Where(i => i.WorktreeRoot is not null)
            .GroupBy(i => i.WorktreeRoot!, PathUtil.Comparer)
            .ToDictionary(g => g.Key, g => g.Count(), PathUtil.Comparer);

        var repos = snapshot.Locations.Values
            .GroupBy(l => l.CommonDir, PathUtil.Comparer)
            .Select(g => (CommonDir: g.Key, Name: g.First().RepoName, Worktrees: g.ToList()))
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var items = new List<IListItem>(repos.Count + 1);
        foreach (var repo in repos)
        {
            var files = repo.Worktrees.Sum(w => itemCounts.GetValueOrDefault(w.WorktreeRoot));
            var main = repo.Worktrees.FirstOrDefault(w => w.Kind == WorktreeKind.Main);
            var linked = repo.Worktrees.Count(w => w.Kind == WorktreeKind.Linked);
            items.Add(new ListItem(new RepoPage(_context, _factory, repo.CommonDir, repo.Name))
            {
                Title = repo.Name,
                Subtitle = $"{Plural(repo.Worktrees.Count, "checkout")} · {Plural(files, "item")} · {(main?.WorktreeRoot ?? Path.GetDirectoryName(repo.CommonDir))}",
                Icon = Icons.Repo,
                Tags = linked > 0 ? [new Tag(Plural(linked, "worktree"))] : [],
                Section = "Repositories",
            });
        }

        var noGit = snapshot.Items.Count(i => i.WorktreeRoot is null);
        if (noGit > 0)
        {
            items.Add(new ListItem(new NoGitPage(_context, _factory))
            {
                Title = "Not in git",
                Subtitle = $"{Plural(noGit, "item")} in folders that are not git repos",
                Icon = Icons.NoGit,
                Tags = [new Tag("no git")],
                Section = "Other",
            });
        }

        return [.. items];
    }

    internal static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count:N0} {noun}s";
}

/// <summary>The worktrees of one repo, main checkout first.</summary>
internal sealed partial class RepoPage : ListPage
{
    private readonly GroveContext _context;
    private readonly ItemFactory _factory;
    private readonly string _commonDir;

    public RepoPage(GroveContext context, ItemFactory factory, string commonDir, string repoName)
    {
        _context = context;
        _factory = factory;
        _commonDir = commonDir;
        Name = "Show worktrees";
        Title = repoName;
        Icon = Icons.Repo;
        PlaceholderText = $"Filter {repoName} worktrees";
    }

    public override IListItem[] GetItems()
    {
        var snapshot = _context.Index.Search.Snapshot;
        return snapshot.Locations.Values
            .Where(l => PathUtil.Comparer.Equals(l.CommonDir, _commonDir))
            .OrderBy(l => l.Kind)
            .ThenBy(l => l.WorktreeName, StringComparer.OrdinalIgnoreCase)
            .Select(l => (IListItem)WorktreeItem(snapshot, l))
            .ToArray();
    }

    private ListItem WorktreeItem(IndexSnapshot snapshot, GitLocation location)
    {
        var count = snapshot.Items.Count(i => PathUtil.Comparer.Equals(i.WorktreeRoot, location.WorktreeRoot) && i.Kind == ItemKind.File);
        var folderItem = new IndexedItem(location.WorktreeRoot, ItemKind.Folder, DateTime.MinValue, location.WorktreeRoot, -1, ItemSource.Catalog);
        var actions = LaunchPlanner.Plan(LaunchContext.From(folderItem, location), [], _context.Environment);
        var (_, more) = _factory.Commands(actions);
        var kind = location.Kind == WorktreeKind.Main ? "main" : "worktree";
        return new ListItem(new WorktreePage(_context, _factory, location))
        {
            Title = location.WorktreeName,
            Subtitle = $"{location.BranchDisplay} · {BrowseReposPage.Plural(count, "file")} · {location.WorktreeRoot}",
            Icon = Icons.Folder,
            Tags = ItemFactory.Tags([location.BranchDisplay, kind], kind),
            MoreCommands = more,
        };
    }
}

/// <summary>The indexed files of one worktree.</summary>
internal sealed partial class WorktreePage : ListPage
{
    private readonly GroveContext _context;
    private readonly ItemFactory _factory;
    private readonly GitLocation _location;

    public WorktreePage(GroveContext context, ItemFactory factory, GitLocation location)
    {
        _context = context;
        _factory = factory;
        _location = location;
        Name = "Show files";
        Title = $"{location.RepoName} · {location.WorktreeName} · {location.BranchDisplay}";
        Icon = Icons.Folder;
        PlaceholderText = "Filter files";
    }

    public override IListItem[] GetItems() =>
        _context.Index.Search.Views
            .Where(v => PathUtil.Comparer.Equals(v.Item.WorktreeRoot, _location.WorktreeRoot) && v.Item.Kind == ItemKind.File)
            .OrderBy(v => v.Item.Path, StringComparer.OrdinalIgnoreCase)
            .Select(v => (IListItem)_factory.CreateWithText(v, v.Item.Name, Path.GetRelativePath(_location.WorktreeRoot, v.Item.Folder) is "." ? "(worktree root)" : Path.GetRelativePath(_location.WorktreeRoot, v.Item.Folder)))
            .ToArray();
}

/// <summary>Indexed items that are not in any git repo, grouped by folder.</summary>
internal sealed partial class NoGitPage : ListPage
{
    private readonly GroveContext _context;
    private readonly ItemFactory _factory;

    public NoGitPage(GroveContext context, ItemFactory factory)
    {
        _context = context;
        _factory = factory;
        Name = "Show items";
        Title = "Not in git";
        Icon = Icons.NoGit;
        PlaceholderText = "Filter files";
    }

    public override IListItem[] GetItems() =>
        _context.Index.Search.Views
            .Where(v => v.Location is null)
            .OrderBy(v => v.Item.Folder, StringComparer.OrdinalIgnoreCase)
            .ThenBy(v => v.Item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(v => (IListItem)_factory.CreateWithText(v, v.Item.Name, v.Item.Folder, section: v.Item.Folder))
            .ToArray();
}
