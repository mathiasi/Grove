using Grove.Core.Index;
using Grove.Core.Launch;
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
            // Switch after Command Palette has hidden itself, so its own focus change does not undo ours.
            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                await System.Threading.Tasks.Task.Delay(150).ConfigureAwait(false);
                Core.VisualStudio.VsInstanceLocator.Activate(running.MainWindow);
            });
            return null;
        }

        return Launcher.Start(action.Spec);
    }

    /// <summary>The VS instance that already has the solution open; gives up after a few seconds if VS is unresponsive.</summary>
    private static Core.VisualStudio.RunningSolution? FindOpenSolution(string solution)
    {
        var lookup = System.Threading.Tasks.Task.Run(() => Core.VisualStudio.VsInstanceLocator.Find(solution));
        try
        {
            return lookup.Wait(LookupTimeout) ? lookup.Result : null;
        }
        catch (System.AggregateException)
        {
            return null;
        }
    }
}
