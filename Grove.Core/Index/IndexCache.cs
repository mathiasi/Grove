using System.Text.Json;
using System.Text.Json.Serialization;
using Grove.Core.Catalog;
using Grove.Core.Git;

namespace Grove.Core.Index;

/// <summary>Saves and loads index snapshots as %LOCALAPPDATA%\Grove\index.json.</summary>
public sealed class IndexCache
{
    public const string FileName = "index.json";

    /// <summary>Bump when the file format changes; older caches are then ignored.</summary>
    internal const int FormatVersion = 1;

    public IndexCache(string directory)
    {
        FilePath = Path.Combine(directory, FileName);
    }

    public string FilePath { get; }

    /// <summary>The cached snapshot, or null if there is none or it is unreadable or outdated.</summary>
    public IndexSnapshot? Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return null;
            }

            using var stream = File.OpenRead(FilePath);
            var file = JsonSerializer.Deserialize(stream, IndexJsonContext.Default.IndexCacheFile);
            if (file is null || file.Version != FormatVersion)
            {
                return null;
            }

            var locations = file.Locations.ToDictionary(l => l.WorktreeRoot, PathUtil.Comparer);
            return new IndexSnapshot(file.Items, locations, file.Worktrees, file.Folders, file.BuiltUtc, file.ConfigFingerprint);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Writes the snapshot atomically (temp file, then replace).</summary>
    public void Save(IndexSnapshot snapshot)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var file = new IndexCacheFile
        {
            Version = FormatVersion,
            BuiltUtc = snapshot.BuiltUtc,
            ConfigFingerprint = snapshot.ConfigFingerprint,
            Locations = [.. snapshot.Locations.Values],
            Items = [.. snapshot.Items],
            Worktrees = [.. snapshot.Worktrees],
            Folders = [.. snapshot.Folders],
        };

        var temp = FilePath + ".tmp";
        using (var stream = File.Create(temp))
        {
            JsonSerializer.Serialize(stream, file, IndexJsonContext.Default.IndexCacheFile);
        }

        File.Move(temp, FilePath, overwrite: true);
    }
}

internal sealed class IndexCacheFile
{
    public int Version { get; set; }

    public DateTime BuiltUtc { get; set; }

    public string ConfigFingerprint { get; set; } = string.Empty;

    public List<GitLocation> Locations { get; set; } = [];

    public List<IndexedItem> Items { get; set; } = [];

    public List<WorktreeStamp> Worktrees { get; set; } = [];

    public List<FolderStamp> Folders { get; set; } = [];
}

internal sealed class LaunchHistoryFile
{
    public Dictionary<string, DateTime> LastLaunchedUtc { get; set; } = [];
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(IndexCacheFile))]
[JsonSerializable(typeof(LaunchHistoryFile))]
[JsonSerializable(typeof(ItemKind))]
[JsonSerializable(typeof(ItemSource))]
[JsonSerializable(typeof(WorktreeKind))]
internal sealed partial class IndexJsonContext : JsonSerializerContext
{
}
