using System;
using System.Threading;
using System.Threading.Tasks;
using Grove.Core;
using Grove.Core.Index;
using Grove.Core.Launch;
using Grove.Core.VisualStudio;

namespace Grove;

/// <summary>Everything the pages and commands share: the index, settings and installed tools.</summary>
internal sealed partial class GroveContext : IDisposable
{
    private readonly object _gate = new();
    private Lazy<Tools> _tools;
    private IndexSnapshot? _iconsWarmedFor;

    public GroveContext()
    {
        Settings = new GroveSettings(GrovePaths.DataDirectory);
        Index = new IndexService(GrovePaths.DataDirectory, () => Settings.IncludeVsRecent);
        _tools = new Lazy<Tools>(FindTools, LazyThreadSafetyMode.ExecutionAndPublication);

        var includeVsRecent = Settings.IncludeVsRecent;
        Settings.Changed += (_, _) =>
        {
            EnvironmentChanged?.Invoke(this, EventArgs.Empty);
            if (Settings.IncludeVsRecent != includeVsRecent)
            {
                includeVsRecent = Settings.IncludeVsRecent;
                Index.RequestFullRefresh(); // the VS recent toggle changes what is indexed
            }
        };

        // A file-type icon finished extracting: list items built with the placeholder must be rebuilt.
        Icons.FileIconsChanged += (_, _) => EnvironmentChanged?.Invoke(this, EventArgs.Empty);

        // Warm up one icon per file type in each new snapshot, so they are ready before anyone searches.
        Index.Changed += (_, _) => WarmUpIcons();

        Index.Start();

        // vswhere takes a moment; find the tools in the background so the first Enter does not wait.
        _ = Task.Run(() =>
        {
            var tools = _tools.Value;
            Settings.SetVisualStudioChoices(tools.VisualStudios);
            EnvironmentChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>Raised when the launch environment (installed tools or preferred VS) changes.</summary>
    public event EventHandler? EnvironmentChanged;

    public GroveSettings Settings { get; }

    public IndexService Index { get; }

    public LaunchEnvironment Environment
    {
        get
        {
            var tools = _tools.Value;
            return new LaunchEnvironment(tools.VisualStudios, Settings.PreferredVsInstanceId, tools.VsCode, tools.Terminal, tools.PowerShell);
        }
    }

    /// <summary>Forgets the tools found so far (e.g. after a refresh, in case something was installed).</summary>
    public void RefreshTools()
    {
        lock (_gate)
        {
            _tools = new Lazy<Tools>(FindTools, LazyThreadSafetyMode.ExecutionAndPublication);
        }

        _ = Task.Run(() =>
        {
            Settings.SetVisualStudioChoices(_tools.Value.VisualStudios);
            EnvironmentChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    public void Dispose() => Index.Dispose();

    private void WarmUpIcons()
    {
        var snapshot = Index.Search.Snapshot;
        if (ReferenceEquals(snapshot, _iconsWarmedFor))
        {
            return;
        }

        _iconsWarmedFor = snapshot;
        var seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in snapshot.Items)
        {
            if (item.Kind == Core.Catalog.ItemKind.File && seen.Add(System.IO.Path.GetExtension(item.Path)))
            {
                _ = Icons.ForItem(item.Path, item.Kind);
            }
        }
    }

    private static Tools FindTools() => new(
        VsWhere.FindInstallations(),
        Launcher.FindVsCode(),
        Launcher.FindTerminal(),
        Launcher.FindPowerShell());

    private sealed record Tools(System.Collections.Generic.IReadOnlyList<VsInstallation> VisualStudios, string? VsCode, string? Terminal, string PowerShell);
}
