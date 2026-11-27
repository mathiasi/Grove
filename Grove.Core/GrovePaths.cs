namespace Grove.Core;

/// <summary>Where Grove keeps its files.</summary>
public static class GrovePaths
{
    /// <summary>%LOCALAPPDATA%\Grove: grove.json, index.json and history.json.</summary>
    /// <remarks>
    /// The extension's manifest disables MSIX file-system write virtualization, so this is the real
    /// folder that other programs (such as VS Code) see, not a per-package copy.
    /// </remarks>
    public static string DataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Grove");
}
