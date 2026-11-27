using Grove.Core.Git;
using Grove.Core.Index;

namespace Grove.Core.Search;

/// <summary>How an indexed item is shown and searched.</summary>
public sealed class ItemView
{
    internal ItemView(IndexedItem item, GitLocation? location)
    {
        Item = item;
        Location = location;
        Title = item.Name;
        Subtitle = string.Empty;
        LocationTag = location is null ? "no git" : location.Kind == WorktreeKind.Main ? "main" : "worktree";
        Tags = location is null ? [LocationTag] : [location.BranchDisplay, LocationTag];
        NameLower = item.Name.ToLowerInvariant();
        Haystack = string.Join(
            ' ',
            item.Name,
            location?.RepoName,
            location?.WorktreeName,
            location?.BranchDisplay,
            location?.ParentRepoName,
            item.Folder).ToLowerInvariant();
    }

    public IndexedItem Item { get; }

    /// <summary>Git location, or null when the item is not in git.</summary>
    public GitLocation? Location { get; }

    /// <summary>The file name, plus a short distinguishing label when other results share the name.</summary>
    public string Title { get; internal set; }

    /// <summary>"repo · worktree · branch · folder", or just the folder when not in git.</summary>
    public string Subtitle { get; internal set; }

    /// <summary>
    /// <see cref="Title"/>, always ending with the location ("· main", "· short-branch", "· no git"),
    /// for places that cannot show tags (Command Palette's main search box).
    /// </summary>
    public string LabelledTitle { get; internal set; } = string.Empty;

    /// <summary>"worktree · branch · repo · folder" (labels first, so they survive truncation), or "no git · folder".</summary>
    public string LabelledSubtitle { get; internal set; } = string.Empty;

    /// <summary>Branch (when in git) and one of "main", "worktree" or "no git".</summary>
    public IReadOnlyList<string> Tags { get; }

    public string LocationTag { get; }

    internal string NameLower { get; }

    internal string Haystack { get; }
}

/// <summary>Builds titles, subtitles and tags for a snapshot.</summary>
public static class ItemPresenter
{
    private const string Separator = " · ";

    public static IReadOnlyList<ItemView> Present(IndexSnapshot snapshot)
    {
        var views = snapshot.Items.Select(i => new ItemView(i, snapshot.LocationOf(i))).ToList();
        foreach (var view in views)
        {
            view.Subtitle = Subtitle(view);
        }

        foreach (var group in views.GroupBy(v => v.Item.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            Disambiguate(group.ToList());
        }

        foreach (var view in views)
        {
            view.LabelledTitle = LabelledTitle(view);
            view.LabelledSubtitle = LabelledSubtitle(view);
        }

        return views;
    }

    private static string LabelledTitle(ItemView view)
    {
        if (!view.Title.Equals(view.Item.Name, StringComparison.Ordinal))
        {
            return view.Title; // already disambiguated with the location
        }

        var label = view.Location is null ? "no git" : BaseLabel(view);

        // A worktree folder is often named after its branch; "x · x" says nothing.
        return label.Equals(view.Item.Name, StringComparison.OrdinalIgnoreCase)
            ? view.Title
            : $"{view.Title}{Separator}{label}";
    }

    private static string LabelledSubtitle(ItemView view)
    {
        var location = view.Location;
        if (location is null)
        {
            return $"no git{Separator}{view.Item.Folder}";
        }

        var repo = location.IsSubmodule ? $"{location.RepoName} (submodule of {location.ParentRepoName})" : location.RepoName;
        return string.Join(Separator, view.LocationTag, location.BranchDisplay, repo, view.Item.Folder);
    }

    /// <summary>The last segment of a branch: "pr/alice/main/reuseConnection" → "reuseConnection".</summary>
    public static string ShortBranch(string branch)
    {
        var slash = branch.LastIndexOf('/');
        return slash >= 0 && slash < branch.Length - 1 ? branch[(slash + 1)..] : branch;
    }

    private static string Subtitle(ItemView view)
    {
        var location = view.Location;
        if (location is null)
        {
            return view.Item.Folder;
        }

        var parts = new List<string>(4)
        {
            location.IsSubmodule ? $"{location.RepoName} (submodule of {location.ParentRepoName})" : location.RepoName,
        };
        if (!location.WorktreeName.Equals(location.RepoName, StringComparison.OrdinalIgnoreCase))
        {
            parts.Add(location.WorktreeName);
        }

        parts.Add(location.BranchDisplay);
        parts.Add(view.Item.Folder);
        return string.Join(Separator, parts);
    }

    /// <summary>
    /// Gives same-named items distinct suffixes, adding detail only where labels still collide:
    /// short branch ("main" for the main checkout) → repo → worktree folder → parent folder.
    /// </summary>
    private static void Disambiguate(List<ItemView> group)
    {
        var labels = group.Select(BaseLabel).ToArray();
        Func<ItemView, string?>[] refinements =
        [
            v => v.Location?.RepoName,
            v => v.Location?.WorktreeName,
            FolderDetail,
        ];

        foreach (var refine in refinements)
        {
            var colliding = Colliding(labels);
            if (colliding.Count == 0)
            {
                break;
            }

            foreach (var indexes in colliding)
            {
                // Only refine with a value that actually differs inside the colliding set.
                var values = indexes.Select(i => refine(group[i])).ToArray();
                if (values.Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2)
                {
                    continue;
                }

                for (var k = 0; k < indexes.Count; k++)
                {
                    if (values[k] is { Length: > 0 } value)
                    {
                        var i = indexes[k];
                        labels[i] = refine == refinements[0] ? $"{value}{Separator}{labels[i]}" : $"{labels[i]}{Separator}{value}";
                    }
                }
            }
        }

        for (var i = 0; i < group.Count; i++)
        {
            group[i].Title = $"{group[i].Item.Name}{Separator}{labels[i]}";
        }
    }

    private static string BaseLabel(ItemView view) => view.Location switch
    {
        null => ParentFolderName(view) ?? view.Item.Folder,
        { Kind: WorktreeKind.Main } => "main",
        { Branch: { } branch } => ShortBranch(branch),
        var location => location.BranchDisplay,
    };

    private static string? ParentFolderName(ItemView view)
    {
        var folder = ContainingFolder(view);
        return folder is null ? null : Path.GetFileName(folder);
    }

    /// <summary>
    /// Last resort: in git, the containing folder relative to the worktree root (empty at the root);
    /// outside git, the folder above the parent folder (the parent is already the base label).
    /// </summary>
    private static string? FolderDetail(ItemView view)
    {
        var folder = ContainingFolder(view);
        if (folder is null)
        {
            return null;
        }

        if (view.Location is { } location)
        {
            return PathUtil.Comparer.Equals(folder, location.WorktreeRoot) ? string.Empty : Path.GetFileName(folder);
        }

        return Path.GetDirectoryName(folder) is { } grandparent ? Path.GetFileName(grandparent) : null;
    }

    private static string? ContainingFolder(ItemView view) =>
        view.Item.Kind == Catalog.ItemKind.Folder ? Path.GetDirectoryName(view.Item.Path) : view.Item.Folder;

    private static List<List<int>> Colliding(string[] labels) =>
        labels.Select((label, index) => (label, index))
            .GroupBy(x => x.label, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Select(x => x.index).ToList())
            .ToList();
}
