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
    public static string? Run(LaunchAction action) => action.Spec is null ? null : Launcher.Start(action.Spec);
}
