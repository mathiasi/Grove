using System.Text.Json.Serialization;

namespace Grove.Core.Git;

public enum WorktreeKind
{
    /// <summary>The repo's main checkout (or, for a bare repo, the worktree on the bare repo's HEAD branch).</summary>
    Main,

    /// <summary>A linked worktree created with <c>git worktree add</c>.</summary>
    Linked,
}

/// <summary>Where a folder lives in git: one instance per worktree root.</summary>
/// <param name="WorktreeRoot">Folder that contains the <c>.git</c> entry.</param>
/// <param name="GitDir">This worktree's own git dir (its HEAD lives here).</param>
/// <param name="CommonDir">The shared git dir; identifies the repo across all its worktrees.</param>
/// <param name="RepoName">Display name of the repo, the same for all its worktrees.</param>
/// <param name="Kind">Main checkout or linked worktree.</param>
/// <param name="Branch">Checked-out branch, or null when HEAD is detached.</param>
/// <param name="DetachedSha">Short commit id when HEAD is detached.</param>
/// <param name="ParentRepoName">For a submodule, the repo that contains it; otherwise null.</param>
public sealed record GitLocation(
    string WorktreeRoot,
    string GitDir,
    string CommonDir,
    string RepoName,
    WorktreeKind Kind,
    string? Branch,
    string? DetachedSha,
    string? ParentRepoName)
{
    /// <summary>Name of the worktree folder.</summary>
    [JsonIgnore]
    public string WorktreeName => Path.GetFileName(WorktreeRoot);

    [JsonIgnore]
    public bool IsDetached => Branch is null;

    [JsonIgnore]
    public bool IsSubmodule => ParentRepoName is not null;

    /// <summary>The branch, or "detached @ 1a2b3c4".</summary>
    [JsonIgnore]
    public string BranchDisplay => Branch ?? $"detached @ {DetachedSha}";
}
