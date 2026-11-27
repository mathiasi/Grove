using System.Text.Json.Serialization;

namespace Grove.Core.Config;

/// <summary>The contents of grove.json.</summary>
public sealed class GroveConfig
{
    public List<CatalogEntry> Catalog { get; set; } = [];

    /// <summary>Folder names that are never descended into, anywhere (case-insensitive).</summary>
    public List<string> SkipFolderNames { get; set; } = [];

    public List<OpenWithRule> OpenWith { get; set; } = [];
}

/// <summary>One folder to index, like a Launchy catalog entry.</summary>
public sealed class CatalogEntry
{
    /// <summary>Folder to scan. Environment variables are expanded.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>File patterns separated by ';' or ',' (e.g. "*.sln;*.slnx").</summary>
    public string Patterns { get; set; } = string.Empty;

    /// <summary>Folder levels to descend. Restarts at every git worktree root.</summary>
    public int Depth { get; set; } = 4;

    /// <summary>Which folders appear as results of their own.</summary>
    public FolderResults Folders { get; set; } = FolderResults.RepoRoots;

    /// <summary>Full paths to leave out, including everything below them.</summary>
    public List<string> Exclude { get; set; } = [];
}

[JsonConverter(typeof(JsonStringEnumConverter<FolderResults>))]
public enum FolderResults
{
    [JsonStringEnumMemberName("none")]
    None,

    /// <summary>Each main checkout and linked worktree root.</summary>
    [JsonStringEnumMemberName("repoRoots")]
    RepoRoots,

    /// <summary>Every folder scanned, like Launchy's "index directories".</summary>
    [JsonStringEnumMemberName("all")]
    All,
}

/// <summary>An extra way to open files that match <see cref="Pattern"/>.</summary>
public sealed class OpenWithRule
{
    /// <summary>File patterns separated by ';' or ','.</summary>
    public string Pattern { get; set; } = string.Empty;

    /// <summary>Action name shown in Command Palette.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Program to run. Environment variables and placeholders are expanded.</summary>
    public string Command { get; set; } = string.Empty;

    /// <summary>Arguments, with placeholders such as {path}, {dir}, {worktree}.</summary>
    public string Args { get; set; } = string.Empty;

    /// <summary>Working folder; defaults to {dir}.</summary>
    public string? WorkingDir { get; set; }

    /// <summary>When true, this rule replaces Enter for matching files.</summary>
    public bool Default { get; set; }
}
