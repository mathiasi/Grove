using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;

namespace Grove.Core.VisualStudio;

/// <summary>A solution from Visual Studio's recent list.</summary>
public sealed record VsRecentItem(string Path, DateTime LastAccessedUtc, bool IsFavorite);

/// <summary>
/// Reads Visual Studio's recent solutions from
/// <c>%LOCALAPPDATA%\Microsoft\VisualStudio\&lt;major&gt;.0_&lt;instanceId&gt;\ApplicationPrivateSettings.xml</c>,
/// where they are stored as JSON in the <c>CodeContainers.Offline</c> setting.
/// </summary>
public static partial class VsRecentReader
{
    private const string SettingsFileName = "ApplicationPrivateSettings.xml";
    private const string CollectionName = "CodeContainers.Offline";

    public static string DefaultSettingsRoot { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft",
        "VisualStudio");

    /// <summary>Recent .sln/.slnx files across all VS instances that still exist, most recent first.</summary>
    public static IReadOnlyList<VsRecentItem> ReadAll(string? settingsRoot = null)
    {
        settingsRoot ??= DefaultSettingsRoot;
        if (!Directory.Exists(settingsRoot))
        {
            return [];
        }

        var byPath = new Dictionary<string, VsRecentItem>(PathUtil.Comparer);
        foreach (var instanceDir in Directory.EnumerateDirectories(settingsRoot))
        {
            if (!InstanceFolder().IsMatch(System.IO.Path.GetFileName(instanceDir)))
            {
                continue;
            }

            var file = System.IO.Path.Combine(instanceDir, SettingsFileName);
            string xml;
            try
            {
                if (!File.Exists(file))
                {
                    continue;
                }

                // VS keeps the file open while running; read with sharing.
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                xml = reader.ReadToEnd();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var item in Parse(xml))
            {
                if (!byPath.TryGetValue(item.Path, out var existing) || existing.LastAccessedUtc < item.LastAccessedUtc)
                {
                    byPath[item.Path] = item;
                }
            }
        }

        return byPath.Values
            .Where(i => File.Exists(i.Path))
            .OrderByDescending(i => i.LastAccessedUtc)
            .ToList();
    }

    /// <summary>Extracts recent .sln/.slnx entries from the XML (does not check that the files exist).</summary>
    public static IReadOnlyList<VsRecentItem> Parse(string xml)
    {
        var json = FindCollectionValue(xml);
        if (json is null)
        {
            return [];
        }

        CodeContainer[]? containers;
        try
        {
            containers = JsonSerializer.Deserialize(json, VsJsonContext.Default.CodeContainerArray);
        }
        catch (JsonException)
        {
            return [];
        }

        var items = new List<VsRecentItem>();
        foreach (var container in containers ?? [])
        {
            var path = container.Value?.LocalProperties?.FullPath ?? container.Key;
            if (container.Value?.LocalProperties?.Type is not 0 || string.IsNullOrWhiteSpace(path) || !IsSolution(path))
            {
                continue;
            }

            try
            {
                path = PathUtil.Normalize(path);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            items.Add(new VsRecentItem(
                path,
                container.Value.LastAccessed?.UtcDateTime ?? DateTime.MinValue,
                container.Value.IsFavorite));
        }

        return items;
    }

    private static bool IsSolution(string path) =>
        path.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase);

    /// <summary>Finds &lt;collection name="CodeContainers.Offline"&gt;&lt;value name="value"&gt;JSON&lt;/value&gt;.</summary>
    private static string? FindCollectionValue(string xml)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.Name == "collection" && reader.GetAttribute("name") == CollectionName)
                {
                    var depth = reader.Depth;
                    while (reader.Read() && reader.Depth > depth)
                    {
                        if (reader.NodeType == XmlNodeType.Element && reader.Name == "value" && reader.GetAttribute("name") == "value")
                        {
                            return reader.ReadElementContentAsString();
                        }
                    }

                    return null;
                }
            }
        }
        catch (XmlException)
        {
        }

        return null;
    }

    [GeneratedRegex(@"^\d+\.\d+_[0-9a-fA-F]+$")]
    private static partial Regex InstanceFolder();
}
