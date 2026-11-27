using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading.Tasks;
using Grove.Core;
using Grove.Core.Catalog;
using Grove.Core.Launch;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Grove;

/// <summary>
/// Icons used by Grove. Command Palette extracts icons itself only from .exe/.dll/.lnk paths, so for
/// other file types Grove asks the shell once per extension (<see cref="ShellIcons"/>), saves a PNG
/// under %LOCALAPPDATA%\Grove\icons and points the item at that image. Until it is ready a document
/// glyph is shown, and <see cref="FileIconsChanged"/> tells the pages to rebuild their items.
/// </summary>
internal static class Icons
{
    private static readonly ConcurrentDictionary<string, IconInfo> ByExtension = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, bool> Started = new(StringComparer.OrdinalIgnoreCase);
    private static readonly System.Threading.SemaphoreSlim Extracting = new(1, 1);
    private const int MaxAttempts = 3;

    /// <summary>Raised (on a background thread) when a file-type icon becomes available.</summary>
    public static event EventHandler? FileIconsChanged;

    /// <summary>Grove's own icon. An emoji needs no image file and renders in colour in Command Palette.</summary>
    public static IconInfo Grove { get; } = new("\U0001F333");

    public static IconInfo Folder { get; } = new("");

    public static IconInfo Document { get; } = new("");

    public static IconInfo Repo { get; } = new("");

    public static IconInfo Refresh { get; } = new("");

    public static IconInfo Edit { get; } = new("");

    public static IconInfo Warning { get; } = new("");

    public static IconInfo NoGit { get; } = new("");

    private static string IconDirectory => Path.Combine(GrovePaths.DataDirectory, "icons");

    public static IconInfo ForItem(string path, ItemKind kind)
    {
        if (kind == ItemKind.Folder)
        {
            return Folder;
        }

        var extension = Path.GetExtension(path);
        if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) || extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            return new IconInfo(path); // the host extracts these itself, per file
        }

        if (extension.Length == 0)
        {
            return Document;
        }

        if (ByExtension.TryGetValue(extension, out var icon))
        {
            return icon;
        }

        if (CachedImage(extension) is { } image)
        {
            return ByExtension.GetOrAdd(extension, new IconInfo(image));
        }

        StartExtraction(extension, path);
        return Document;
    }

    /// <summary>Forgets extracted icons (used by Refresh, in case a file association changed).</summary>
    public static void ClearFileIcons()
    {
        ByExtension.Clear();
        Started.Clear();
        try
        {
            if (Directory.Exists(IconDirectory))
            {
                Directory.Delete(IconDirectory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            GroveLog.Write($"Could not clear the icon cache: {ex.Message}");
        }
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

    private static string? CachedImage(string extension)
    {
        var file = Path.Combine(IconDirectory, extension.TrimStart('.') + ".png");
        return File.Exists(file) ? file : null;
    }

    private static void StartExtraction(string extension, string samplePath)
    {
        if (!Started.TryAdd(extension, true))
        {
            return; // already extracting, or it failed earlier in this session
        }

        _ = Task.Run(async () =>
        {
            var file = Path.Combine(IconDirectory, extension.TrimStart('.') + ".png");

            // One at a time, and retried: a shell icon handler can fail while it is first being loaded
            // into this process (seen with Visual Studio's handler for .slnx).
            await Extracting.WaitAsync().ConfigureAwait(false);
            try
            {
                for (var attempt = 1; attempt <= MaxAttempts; attempt++)
                {
                    var error = ShellIcons.TrySaveAsPng(samplePath, file);
                    if (error is null)
                    {
                        ByExtension[extension] = new IconInfo(file);
                        GroveLog.Write($"Cached shell icon for {extension} (attempt {attempt})");
                        FileIconsChanged?.Invoke(null, EventArgs.Empty);
                        return;
                    }

                    GroveLog.Write($"Shell icon for {extension} ({samplePath}) attempt {attempt} failed: {error}");
                    await Task.Delay(TimeSpan.FromSeconds(attempt)).ConfigureAwait(false);
                }
            }
            finally
            {
                Extracting.Release();
            }
        });
    }
}
