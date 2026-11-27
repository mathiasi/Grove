using Grove.Core;
using Grove.Core.Index;
using Grove.Core.Launch;
using Grove.Core.VisualStudio;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Grove.Commands;

/// <summary>Runs one <see cref="LaunchAction"/> and records it in the launch history.</summary>
internal sealed partial class LaunchCommand : InvokableCommand
{
    private readonly LaunchAction _action;
    private readonly LaunchHistory _history;

    public LaunchCommand(LaunchAction action, LaunchHistory history)
    {
        _action = action;
        _history = history;
        Name = action.Name;
        Icon = Icons.ForAction(action);
    }

    public override ICommandResult Invoke()
    {
        if (_action.Spec is null)
        {
            return CommandResult.KeepOpen();
        }

        if (_action.HistoryPath is { } path)
        {
            _history.Record(path);
        }

        var error = ActionRunner.Run(_action);
        return error is null ? CommandResult.Dismiss() : CommandResult.ShowToast(error);
    }
}

/// <summary>Starts an action, handling the kinds that need more than starting a process.</summary>
internal static class ActionRunner
{
    private static readonly System.TimeSpan LookupTimeout = System.TimeSpan.FromSeconds(3);

    public static string? Run(LaunchAction action)
    {
        if (action.Spec is null)
        {
            return null;
        }

        if (action.Kind == LaunchActionKind.VisualStudio && action.HistoryPath is { } solution && FindOpenSolution(solution) is { } running)
        {
            // Try now, while Command Palette is still in front: any right to set the foreground that
            // this process has lasts only until the foreground changes.
            var window = running.MainWindow;
            VsInstanceLocator.Activate(window, " (on Enter)");

            // Command Palette hides itself after we return, which can move the focus again; check once more.
            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                await System.Threading.Tasks.Task.Delay(300).ConfigureAwait(false);
                if (!VsInstanceLocator.IsForeground(window))
                {
                    VsInstanceLocator.Activate(window, " (after hide)");
                }
                else
                {
                    GroveLog.Write($"VS window 0x{window:X} still in front after Command Palette hid");
                }
            });
            return null;
        }

        var error = Launcher.Start(action.Spec);
        GroveLog.Write($"Started {action.Spec.FileName} {action.Spec.Arguments}{(error is null ? string.Empty : $" — failed: {error}")}");
        return error;
    }

    /// <summary>The VS instance that already has the solution open; gives up after a few seconds if VS is unresponsive.</summary>
    private static RunningSolution? FindOpenSolution(string solution)
    {
        var lookup = System.Threading.Tasks.Task.Run(() => VsInstanceLocator.Find(solution));
        try
        {
            if (lookup.Wait(LookupTimeout))
            {
                return lookup.Result;
            }

            GroveLog.Write($"VS lookup for {solution} timed out after {LookupTimeout.TotalSeconds:F0} s");
            return null;
        }
        catch (System.AggregateException ex)
        {
            GroveLog.Write($"VS lookup for {solution} failed: {ex.InnerException?.Message}");
            return null;
        }
    }
}
