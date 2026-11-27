using System.Text.Json;

namespace Grove.Core.Config;

/// <summary>Result of loading grove.json.</summary>
/// <param name="Config">The usable config, or null when the file could not be parsed at all.</param>
/// <param name="Problems">Human-readable problems; entries with problems are left out of <paramref name="Config"/>.</param>
public sealed record ConfigLoadResult(GroveConfig? Config, IReadOnlyList<string> Problems)
{
    public bool Succeeded => Config is not null;
}

/// <summary>Loads grove.json from a folder, creating it with defaults on first use, and watches it for changes.</summary>
public sealed class ConfigStore : IDisposable
{
    public const string FileName = "grove.json";

    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);

    private readonly object _gate = new();
    private FileSystemWatcher? _watcher;
    private Timer? _debounceTimer;

    public ConfigStore(string directory)
    {
        Directory = directory;
        FilePath = System.IO.Path.Combine(directory, FileName);
    }

    /// <summary>Raised (debounced, on a thread-pool thread) after grove.json changes on disk.</summary>
    public event EventHandler? Changed;

    public string Directory { get; }

    public string FilePath { get; }

    /// <summary>Reads grove.json, writing the default file first if it does not exist.</summary>
    public ConfigLoadResult Load()
    {
        if (!File.Exists(FilePath))
        {
            System.IO.Directory.CreateDirectory(Directory);
            File.WriteAllText(FilePath, DefaultConfig.Json);
        }

        string text;
        try
        {
            text = File.ReadAllText(FilePath);
        }
        catch (IOException ex)
        {
            return new ConfigLoadResult(null, [$"{FileName}: {ex.Message}"]);
        }

        return Parse(text);
    }

    /// <summary>Parses and validates grove.json text.</summary>
    public static ConfigLoadResult Parse(string json)
    {
        GroveConfig? config;
        try
        {
            config = JsonSerializer.Deserialize(json, ConfigJsonContext.Default.GroveConfig);
        }
        catch (JsonException ex)
        {
            return new ConfigLoadResult(null, [FormatJsonError(ex)]);
        }

        if (config is null)
        {
            return new ConfigLoadResult(null, [$"{FileName} is empty."]);
        }

        var problems = new List<string>();
        config.Catalog = Validate(config.Catalog, ValidateEntry, "catalog", problems);
        config.OpenWith = Validate(config.OpenWith, ValidateRule, "openWith", problems);
        config.SkipFolderNames = config.SkipFolderNames
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .ToList();
        return new ConfigLoadResult(config, problems);
    }

    /// <summary>Starts raising <see cref="Changed"/> when grove.json is saved.</summary>
    public void StartWatching()
    {
        lock (_gate)
        {
            if (_watcher is not null)
            {
                return;
            }

            System.IO.Directory.CreateDirectory(Directory);
            _debounceTimer = new Timer(_ => Changed?.Invoke(this, EventArgs.Empty));
            _watcher = new FileSystemWatcher(Directory, FileName)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            };

            // Editors save either in place or by writing a temp file and renaming it over the original.
            _watcher.Changed += OnFileEvent;
            _watcher.Created += OnFileEvent;
            _watcher.Renamed += OnFileEvent;
            _watcher.EnableRaisingEvents = true;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _watcher?.Dispose();
            _watcher = null;
            _debounceTimer?.Dispose();
            _debounceTimer = null;
        }
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        lock (_gate)
        {
            _debounceTimer?.Change(Debounce, Timeout.InfiniteTimeSpan);
        }
    }

    private static List<T> Validate<T>(List<T>? items, Func<T, string?> validate, string section, List<string> problems)
    {
        var valid = new List<T>();
        if (items is null)
        {
            return valid;
        }

        for (var i = 0; i < items.Count; i++)
        {
            var problem = items[i] is null ? "entry is empty" : validate(items[i]);
            if (problem is null)
            {
                valid.Add(items[i]);
            }
            else
            {
                problems.Add($"{section}[{i}]: {problem}");
            }
        }

        return valid;
    }

    private static string? ValidateEntry(CatalogEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Path))
        {
            return "\"path\" is missing.";
        }

        if (PatternList.Parse(entry.Patterns).IsEmpty && entry.Folders != FolderResults.All)
        {
            return "\"patterns\" is missing.";
        }

        if (entry.Depth < 0)
        {
            return "\"depth\" must be 0 or more.";
        }

        try
        {
            entry.Path = NormalizePath(entry.Path);
            entry.Exclude = (entry.Exclude ?? [])
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(NormalizePath)
                .ToList();
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return $"invalid path ({ex.Message})";
        }

        return null;
    }

    private static string? ValidateRule(OpenWithRule rule)
    {
        if (PatternList.Parse(rule.Pattern).IsEmpty)
        {
            return "\"pattern\" is missing.";
        }

        if (string.IsNullOrWhiteSpace(rule.Command))
        {
            return "\"command\" is missing.";
        }

        if (string.IsNullOrWhiteSpace(rule.Name))
        {
            rule.Name = $"Open with {System.IO.Path.GetFileNameWithoutExtension(rule.Command)}";
        }

        return null;
    }

    private static string NormalizePath(string path) =>
        PathUtil.Normalize(Environment.ExpandEnvironmentVariables(path.Trim()));

    private static string FormatJsonError(JsonException ex)
    {
        // System.Text.Json messages end with " Path: $.x | LineNumber: n | BytePositionInLine: m."
        var message = ex.Message;
        var cut = message.IndexOf(" Path:", StringComparison.Ordinal);
        if (cut < 0)
        {
            cut = message.IndexOf(" LineNumber:", StringComparison.Ordinal);
        }

        if (cut > 0)
        {
            message = message[..cut];
        }

        var where = ex.LineNumber is { } line
            ? $"line {line + 1}, column {(ex.BytePositionInLine ?? 0) + 1}"
            : "unknown position";
        var at = string.IsNullOrEmpty(ex.Path) || ex.Path == "$" ? string.Empty : $" (at {ex.Path})";
        return $"{FileName} {where}{at}: {message.Trim()}";
    }
}
