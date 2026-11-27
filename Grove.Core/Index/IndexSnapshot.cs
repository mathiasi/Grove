using System.Text.Json.Serialization;
using Grove.Core.Catalog;
using Grove.Core.Git;

namespace Grove.Core.Index;

public enum ItemSource
{
    Catalog,
    VisualStudioRecent,
}

/// <summary>One launchable file or folder in the index.</summary>
/// <param name="Path">Full path.</param>
/// <param name="Kind">File or folder.</param>
/// <param name="LastWriteUtc">Last-modified time when indexed.</param>
/// <param name="WorktreeRoot">Worktree root it belongs to (key into <see cref="IndexSnapshot.Locations"/>), or null for no git.</param>
/// <param name="EntryIndex">Catalog entry that found it, or -1 when it came from the VS recent list.</param>
/// <param name="Source">Why it is in the index.</param>
public sealed record IndexedItem(string Path, ItemKind Kind, DateTime LastWriteUtc, string? WorktreeRoot, int EntryIndex, ItemSource Source)
{
    /// <summary>File or folder name.</summary>
    [JsonIgnore]
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>The folder to open in Explorer/Terminal: the item itself for folders, else its parent.</summary>
    [JsonIgnore]
    public string Folder => Kind == ItemKind.Folder ? Path : System.IO.Path.GetDirectoryName(Path) ?? Path;
}

/// <summary>Timestamps of a worktree's HEAD and index files, used to notice branch switches and checkouts cheaply.</summary>
/// <param name="Root">Worktree root.</param>
/// <param name="EntryIndex">Catalog entry whose patterns apply to it, or -1 if it was only reached through the VS recent list.</param>
public sealed record WorktreeStamp(string Root, int EntryIndex, DateTime HeadUtc, DateTime IndexUtc);

/// <summary>Timestamp of a folder whose direct contents matter: a catalog root, or a repo's <c>worktrees</c> admin folder.</summary>
/// <param name="Path">The folder.</param>
/// <param name="WriteUtc">Its last-write time, or <see cref="DateTime.MinValue"/> if it did not exist.</param>
/// <param name="CommonDir">For a <c>worktrees</c> folder, the repo's common git dir; null for a catalog root.</param>
public sealed record FolderStamp(string Path, DateTime WriteUtc, string? CommonDir);

/// <summary>An immutable view of everything Grove has indexed. Replaced wholesale on every refresh.</summary>
public sealed class IndexSnapshot
{
    public IndexSnapshot(
        IReadOnlyList<IndexedItem> items,
        IReadOnlyDictionary<string, GitLocation> locations,
        IReadOnlyList<WorktreeStamp> worktrees,
        IReadOnlyList<FolderStamp> folders,
        DateTime builtUtc,
        string configFingerprint)
    {
        Items = items;
        Locations = locations;
        Worktrees = worktrees;
        Folders = folders;
        BuiltUtc = builtUtc;
        ConfigFingerprint = configFingerprint;
    }

    public static IndexSnapshot Empty { get; } = new(
        [],
        new Dictionary<string, GitLocation>(PathUtil.Comparer),
        [],
        [],
        DateTime.MinValue,
        string.Empty);

    public IReadOnlyList<IndexedItem> Items { get; }

    /// <summary>Git location per worktree root.</summary>
    public IReadOnlyDictionary<string, GitLocation> Locations { get; }

    public IReadOnlyList<WorktreeStamp> Worktrees { get; }

    public IReadOnlyList<FolderStamp> Folders { get; }

    public DateTime BuiltUtc { get; }

    /// <summary>Identifies the config the snapshot was built from; a mismatch means a full rebuild is due.</summary>
    public string ConfigFingerprint { get; }

    public bool IsEmpty => BuiltUtc == DateTime.MinValue;

    public GitLocation? LocationOf(IndexedItem item) =>
        item.WorktreeRoot is not null && Locations.TryGetValue(item.WorktreeRoot, out var location) ? location : null;
}
