using System.Text.Json;

namespace Grove.Core.Index;

/// <summary>When each path was last launched through Grove; persisted as history.json. Thread-safe.</summary>
public sealed class LaunchHistory
{
    public const string FileName = "history.json";

    private readonly object _gate = new();
    private Dictionary<string, DateTime> _lastLaunched = new(PathUtil.Comparer);

    public LaunchHistory(string directory)
    {
        FilePath = Path.Combine(directory, FileName);
    }

    public string FilePath { get; }

    /// <summary>Raised after a launch is recorded, so result lists can re-sort.</summary>
    public event EventHandler? Changed;

    /// <summary>Increments on every change, so callers can tell when their sort order is stale.</summary>
    public long Version { get; private set; }

    public void Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return;
            }

            using var stream = File.OpenRead(FilePath);
            var file = JsonSerializer.Deserialize(stream, IndexJsonContext.Default.LaunchHistoryFile);
            lock (_gate)
            {
                _lastLaunched = new Dictionary<string, DateTime>(file?.LastLaunchedUtc ?? [], PathUtil.Comparer);
                Version++;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // A broken history is not worth failing over; start fresh.
        }
    }

    public DateTime? LastLaunched(string path)
    {
        lock (_gate)
        {
            return _lastLaunched.TryGetValue(path, out var when) ? when : null;
        }
    }

    /// <summary>Records a launch and saves the file.</summary>
    public void Record(string path, DateTime? whenUtc = null)
    {
        LaunchHistoryFile file;
        lock (_gate)
        {
            _lastLaunched[path] = whenUtc ?? DateTime.UtcNow;
            Version++;
            file = new LaunchHistoryFile { LastLaunchedUtc = new Dictionary<string, DateTime>(_lastLaunched) };
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(file, IndexJsonContext.Default.LaunchHistoryFile));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep the in-memory value; the next launch tries again.
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
