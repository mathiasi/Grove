using Grove.Core.Launch;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Grove.Commands;

/// <summary>"Refresh": a full background rescan.</summary>
internal sealed partial class RefreshCommand : InvokableCommand
{
    private readonly GroveContext _context;

    public RefreshCommand(GroveContext context)
    {
        _context = context;
        Id = "grove.refresh";
        Name = "Refresh";
        Icon = Icons.Refresh;
    }

    public override ICommandResult Invoke()
    {
        _context.RefreshTools();
        Icons.ClearFileIcons();
        _context.Index.RequestFullRefresh();
        return CommandResult.ShowToast("Grove is rescanning the catalog in the background.");
    }
}

/// <summary>"Edit Grove catalog": opens grove.json; Grove reloads it on save.</summary>
internal sealed partial class EditCatalogCommand : InvokableCommand
{
    private readonly GroveContext _context;

    public EditCatalogCommand(GroveContext context)
    {
        _context = context;
        Id = "grove.editCatalog";
        Name = "Edit catalog";
        Icon = Icons.Edit;
    }

    public override ICommandResult Invoke()
    {
        var path = _context.Index.ConfigPath;
        var error = Launcher.Start(new LaunchSpec(path, string.Empty, System.IO.Path.GetDirectoryName(path), UseShellExecute: true));
        return error is null ? CommandResult.Dismiss() : CommandResult.ShowToast(error);
    }
}
