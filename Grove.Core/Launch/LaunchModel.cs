using Grove.Core.Catalog;
using Grove.Core.Git;
using Grove.Core.Index;
using Grove.Core.VisualStudio;

namespace Grove.Core.Launch;

/// <summary>The values open-with placeholders expand to.</summary>
/// <param name="Path">{path}: the file or folder.</param>
/// <param name="Dir">{dir}: the folder containing it (the folder itself for folder items).</param>
/// <param name="Worktree">{worktree}: its worktree root, or {dir} when it is not in git.</param>
/// <param name="Name">{name}: file or folder name.</param>
/// <param name="Repo">{repo}: repo name, or empty.</param>
/// <param name="Branch">{branch}: branch name, or empty when not in git or detached.</param>
/// <param name="IsFolder">True for folder items.</param>
/// <param name="InGit">True when the item is in a git worktree.</param>
public sealed record LaunchContext(string Path, string Dir, string Worktree, string Name, string Repo, string Branch, bool IsFolder, bool InGit)
{
    public static LaunchContext From(IndexedItem item, GitLocation? location) => new(
        item.Path,
        item.Folder,
        location?.WorktreeRoot ?? item.Folder,
        item.Name,
        location?.RepoName ?? string.Empty,
        location?.Branch ?? string.Empty,
        item.Kind == ItemKind.Folder,
        location is not null);
}

/// <summary>A process to start.</summary>
/// <param name="FileName">Program, or the document itself for <see cref="UseShellExecute"/> opens.</param>
/// <param name="Arguments">Command-line arguments, already quoted.</param>
/// <param name="WorkingDirectory">Working folder, or null.</param>
/// <param name="UseShellExecute">Open through the shell (file associations, App Paths).</param>
/// <param name="RunAsAdmin">Start elevated ("runas").</param>
public sealed record LaunchSpec(string FileName, string Arguments, string? WorkingDirectory, bool UseShellExecute, bool RunAsAdmin = false);

public enum LaunchActionKind
{
    /// <summary>Open with the Windows default handler.</summary>
    ShellOpen,

    /// <summary>A user-defined open-with rule.</summary>
    Rule,

    /// <summary>Open a solution in Visual Studio (switching to an open instance when there is one).</summary>
    VisualStudio,

    Explorer,
    Terminal,
    VsCode,
    RunAsAdmin,
    CopyPath,
    CopyBranch,
}

/// <summary>Something the user can do with an item. Either <see cref="Spec"/> or <see cref="CopyText"/> is set.</summary>
public sealed record LaunchAction(LaunchActionKind Kind, string Name, LaunchSpec? Spec, string? CopyText = null, VsInstallation? VisualStudio = null)
{
    /// <summary>The path that counts as "launched" for the history (null for copy actions).</summary>
    public string? HistoryPath { get; init; }
}

/// <summary>Installed tools the planner can offer. Built once by the extension; tests pass fakes.</summary>
/// <param name="VisualStudios">Installations from vswhere, newest first.</param>
/// <param name="PreferredVsInstanceId">Instance id from settings, or null for the newest.</param>
/// <param name="VsCodePath">Code.exe (or code.cmd), or null if not found.</param>
/// <param name="TerminalPath">wt.exe, or null if not found.</param>
/// <param name="PowerShellPath">pwsh.exe or powershell.exe.</param>
public sealed record LaunchEnvironment(
    IReadOnlyList<VsInstallation> VisualStudios,
    string? PreferredVsInstanceId,
    string? VsCodePath,
    string? TerminalPath,
    string PowerShellPath)
{
    public VsInstallation? PreferredVisualStudio =>
        VisualStudios.FirstOrDefault(v => v.InstanceId == PreferredVsInstanceId) ?? (VisualStudios.Count > 0 ? VisualStudios[0] : null);
}
