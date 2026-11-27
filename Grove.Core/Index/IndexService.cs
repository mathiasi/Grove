using System.Diagnostics;
using Grove.Core.Config;
using Grove.Core.Search;
using Grove.Core.VisualStudio;

namespace Grove.Core.Index;

/// <summary>
/// Owns the index for the extension: loads the cached snapshot, refreshes it on a below-normal
/// priority background thread, and keeps it fresh with cheap checks on page open, a periodic full
/// rescan, and a reload whenever grove.json is saved. Never scans on the caller's thread.
/// </summary>
public sealed class IndexService : IDisposable
{
    private readonly ConfigStore _configStore;
    private readonly IndexCache _cache;
    private readonly Func<bool> _includeVsRecent;
    private readonly Func<IReadOnlyList<VsRecentItem>> _readVsRecent;
    private readonly AutoResetEvent _wake = new(false);
    private readonly object _gate = new();
    private Thread? _worker;
    private Timer? _periodic;
    private volatile bool _disposed;
    private bool _fullRequested;
    private bool _checkRequested;
    private DateTime _lastCheckUtc = DateTime.MinValue;
    private GroveConfig? _config;

    /// <param name="dataDirectory">Folder for grove.json, index.json and history.json.</param>
    /// <param name="includeVsRecent">Read on every refresh: whether to include Visual Studio's recent solutions.</param>
    /// <param name="readVsRecent">Source of VS recent solutions (tests substitute their own).</param>
    public IndexService(string dataDirectory, Func<bool>? includeVsRecent = null, Func<IReadOnlyList<VsRecentItem>>? readVsRecent = null)
    {
        DataDirectory = dataDirectory;
        _configStore = new ConfigStore(dataDirectory);
        _cache = new IndexCache(dataDirectory);
        History = new LaunchHistory(dataDirectory);
        _includeVsRecent = includeVsRecent ?? (() => true);
        _readVsRecent = readVsRecent ?? (() => VsRecentReader.ReadAll());
    }

    /// <summary>Raised on a background thread whenever <see cref="Search"/>, <see cref="IsRefreshing"/> or <see cref="ConfigProblems"/> change.</summary>
    public event EventHandler? Changed;

    public string DataDirectory { get; }

    public string ConfigPath => _configStore.FilePath;

    public LaunchHistory History { get; }

    /// <summary>The current searchable snapshot. Swapped atomically after each refresh.</summary>
    public SearchIndex Search { get; private set; } = SearchIndex.Empty;

    public bool IsRefreshing { get; private set; }

    /// <summary>The last grove.json that loaded successfully, or null before the first load.</summary>
    public GroveConfig? Config => _config;

    /// <summary>Problems from the last grove.json load (empty when it is fine).</summary>
    public IReadOnlyList<string> ConfigProblems { get; private set; } = [];

    /// <summary>The most recent refresh failure, if any.</summary>
    public string? LastError { get; private set; }

    /// <summary>How long the last full scan took.</summary>
    public TimeSpan? LastFullScanDuration { get; private set; }

    /// <summary>Minimum time between page-open freshness checks.</summary>
    public TimeSpan CheckThrottle { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>A cached snapshot older than this is rebuilt at startup.</summary>
    public TimeSpan MaxCacheAge { get; set; } = TimeSpan.FromHours(6);

    /// <summary>How often a full rescan runs while the extension is alive.</summary>
    public TimeSpan FullRescanInterval { get; set; } = TimeSpan.FromHours(2);

    /// <summary>Loads config, history and cache, then starts background refreshing.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_worker is not null)
            {
                return;
            }

            _worker = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Priority = ThreadPriority.BelowNormal,
                Name = "Grove index",
            };
            _worker.Start();
        }
    }

    /// <summary>Queues a full rescan (the "Refresh" command).</summary>
    public void RequestFullRefresh()
    {
        lock (_gate)
        {
            _fullRequested = true;
        }

        _wake.Set();
    }

    /// <summary>Call when the search page opens: queues a cheap freshness check, at most every <see cref="CheckThrottle"/>.</summary>
    public void OnPageOpened()
    {
        lock (_gate)
        {
            if (DateTime.UtcNow - _lastCheckUtc < CheckThrottle)
            {
                return;
            }

            _lastCheckUtc = DateTime.UtcNow;
            _checkRequested = true;
        }

        _wake.Set();
    }

    public void Dispose()
    {
        _disposed = true;
        _wake.Set();
        _periodic?.Dispose();
        _configStore.Dispose();
        _worker?.Join(TimeSpan.FromSeconds(2));
        _wake.Dispose();
    }

    private void WorkerLoop()
    {
        Initialize();
        while (!_disposed)
        {
            bool full;
            bool check;
            lock (_gate)
            {
                full = _fullRequested;
                check = _checkRequested;
                _fullRequested = _checkRequested = false;
            }

            if (full || check)
            {
                Refresh(full);
                continue;
            }

            _wake.WaitOne();
        }
    }

    private void Initialize()
    {
        History.Load();
        LoadConfig();
        _configStore.Changed += (_, _) =>
        {
            var fingerprint = _config is null ? null : CurrentBuilder(_config).Fingerprint;
            LoadConfig();
            if (_config is not null && CurrentBuilder(_config).Fingerprint != fingerprint)
            {
                RequestFullRefresh();
            }
        };
        _configStore.StartWatching();

        var cached = _cache.Load();
        if (cached is not null)
        {
            Publish(new SearchIndex(cached));
        }

        var stale = cached is null
            || DateTime.UtcNow - cached.BuiltUtc > MaxCacheAge
            || (_config is not null && cached.ConfigFingerprint != CurrentBuilder(_config).Fingerprint);
        lock (_gate)
        {
            if (stale)
            {
                _fullRequested = true;
            }
            else
            {
                _checkRequested = true;
                _lastCheckUtc = DateTime.UtcNow;
            }
        }

        _periodic = new Timer(_ => RequestFullRefresh(), null, FullRescanInterval, FullRescanInterval);
    }

    private void LoadConfig()
    {
        var result = _configStore.Load();
        if (result.Config is not null)
        {
            _config = result.Config;
        }

        ConfigProblems = result.Problems;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private IndexBuilder CurrentBuilder(GroveConfig config) =>
        new(config, _includeVsRecent() ? _readVsRecent : null);

    private void Refresh(bool full)
    {
        var config = _config;
        if (config is null)
        {
            return;
        }

        IsRefreshing = true;
        Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            var builder = CurrentBuilder(config);
            var current = Search.Snapshot;
            IndexSnapshot? next;
            if (full || current.IsEmpty || current.ConfigFingerprint != builder.Fingerprint)
            {
                var stopwatch = Stopwatch.StartNew();
                next = builder.BuildFull();
                LastFullScanDuration = stopwatch.Elapsed;
            }
            else
            {
                var report = FreshnessChecker.Check(current);
                next = report.HasChanges ? builder.Update(current, report) : null;
            }

            if (next is not null)
            {
                Search = new SearchIndex(next);
                _cache.Save(next);
                GroveLog.Write(full || current.IsEmpty
                    ? $"Full scan: {next.Items.Count:N0} items, {next.Locations.Count:N0} worktrees in {LastFullScanDuration?.TotalSeconds:F1} s"
                    : $"Incremental update: {next.Items.Count:N0} items, {next.Locations.Count:N0} worktrees");
            }

            LastError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            LastError = ex.Message;
            GroveLog.Write($"Index refresh failed: {ex}");
        }
        finally
        {
            IsRefreshing = false;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Publish(SearchIndex search)
    {
        Search = search;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
