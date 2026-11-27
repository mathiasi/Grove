using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using Grove.Core.Catalog;
using Grove.Core.Launch;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Grove;

/// <summary>Icons used by Grove. Segoe Fluent glyphs, or shell icons the host extracts from a path.</summary>
internal static class Icons
{
    private static readonly HashSet<string> PerFileIconExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".lnk", ".url", ".ico", ".appref-ms",
    };

    // One representative path per extension: every .sln has the same shell icon, so the host only
    // needs to extract it once instead of thousands of times.
    private static readonly ConcurrentDictionary<string, IconInfo> ByExtension = new(StringComparer.OrdinalIgnoreCase);

    public static IconInfo Grove { get; } = IconHelpers.FromRelativePath("Assets\\StoreLogo.png");

    public static IconInfo Folder { get; } = new("");

    public static IconInfo Repo { get; } = new("");

    public static IconInfo Refresh { get; } = new("");

    public static IconInfo Edit { get; } = new("");

    public static IconInfo Warning { get; } = new("");

    public static IconInfo NoGit { get; } = new("");

    public static IconInfo ForItem(string path, ItemKind kind)
    {
        if (kind == ItemKind.Folder)
        {
            return Folder;
        }

        var extension = Path.GetExtension(path);
        if (PerFileIconExtensions.Contains(extension) || extension.Length == 0)
        {
            return new IconInfo(path);
        }

        return ByExtension.GetOrAdd(extension, _ => new IconInfo(path));
    }

    public static IconInfo ForAction(LaunchAction action) => action.Kind switch
    {
        LaunchActionKind.VisualStudio when action.VisualStudio is { } vs => new IconInfo(vs.DevenvPath),
        LaunchActionKind.VsCode when action.Spec is { } spec && spec.FileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) => new IconInfo(spec.FileName),
        LaunchActionKind.ShellOpen => new IconInfo(""),
        LaunchActionKind.Rule => new IconInfo(""),
        LaunchActionKind.Explorer => new IconInfo(""),
        LaunchActionKind.Terminal => new IconInfo(""),
        LaunchActionKind.VsCode => new IconInfo(""),
        LaunchActionKind.RunAsAdmin => new IconInfo(""),
        LaunchActionKind.CopyPath or LaunchActionKind.CopyBranch => new IconInfo(""),
        _ => new IconInfo(""),
    };
}
