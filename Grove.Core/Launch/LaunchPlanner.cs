using Grove.Core.Config;

namespace Grove.Core.Launch;

/// <summary>
/// Decides what Enter does for an item and which extra actions it gets. Pure: nothing is started here.
/// </summary>
public static class LaunchPlanner
{
    private static readonly HashSet<string> RunnableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".bat", ".cmd", ".ps1",
    };

    private static readonly HashSet<string> SolutionExtensions = new(StringComparer.OrdinalIgnoreCase) { ".sln", ".slnx" };

    /// <summary>All actions for an item; the first one is the default (Enter).</summary>
    public static IReadOnlyList<LaunchAction> Plan(LaunchContext context, IReadOnlyList<OpenWithRule> rules, LaunchEnvironment environment)
    {
        var actions = new List<LaunchAction>();
        var extension = context.IsFolder ? string.Empty : Path.GetExtension(context.Name);
        var matchingRules = context.IsFolder
            ? []
            : rules.Where(r => PatternList.Parse(r.Pattern).Matches(context.Name)).ToList();
        var defaultRule = matchingRules.FirstOrDefault(r => r.Default);

        // Enter
        if (defaultRule is not null)
        {
            actions.Add(FromRule(defaultRule, context));
        }
        else if (SolutionExtensions.Contains(extension) && environment.PreferredVisualStudio is { } preferred)
        {
            actions.Add(OpenInVisualStudio(preferred, context, $"Open in {preferred.Label}"));
        }
        else
        {
            actions.Add(new LaunchAction(LaunchActionKind.ShellOpen, "Open", new LaunchSpec(context.Path, string.Empty, context.Dir, UseShellExecute: true))
            {
                HistoryPath = context.Path,
            });
        }

        // Specific Visual Studio installations, when there is a choice.
        if (SolutionExtensions.Contains(extension) && environment.VisualStudios.Count > 1)
        {
            var primaryVs = defaultRule is null ? environment.PreferredVisualStudio : null;
            foreach (var vs in environment.VisualStudios.Where(v => v != primaryVs))
            {
                actions.Add(OpenInVisualStudio(vs, context, $"Open in {vs.Label}"));
            }
        }

        // The other matching rules, in file order.
        foreach (var rule in matchingRules.Where(r => r != defaultRule))
        {
            actions.Add(FromRule(rule, context));
        }

        var place = context.InGit ? "worktree" : "folder";
        var target = context.Worktree;
        actions.Add(new LaunchAction(
            LaunchActionKind.Explorer,
            $"Open {place} in Explorer",
            new LaunchSpec("explorer.exe", CommandLine.Quote(target), target, UseShellExecute: false)));

        if (environment.TerminalPath is { } terminal)
        {
            actions.Add(new LaunchAction(
                LaunchActionKind.Terminal,
                $"Open Terminal in {place}",
                new LaunchSpec(terminal, $"-d {CommandLine.Quote(target)}", target, UseShellExecute: false)));
        }

        if (environment.VsCodePath is { } code)
        {
            actions.Add(new LaunchAction(
                LaunchActionKind.VsCode,
                $"Open {place} in VS Code",
                new LaunchSpec(code, CommandLine.Quote(target), target, UseShellExecute: false)));
        }

        actions.Add(new LaunchAction(LaunchActionKind.CopyPath, "Copy path", null, context.Path));
        if (context.Branch.Length > 0)
        {
            actions.Add(new LaunchAction(LaunchActionKind.CopyBranch, "Copy branch name", null, context.Branch));
        }

        if (RunnableExtensions.Contains(extension))
        {
            var spec = extension.Equals(".ps1", StringComparison.OrdinalIgnoreCase)
                ? new LaunchSpec(environment.PowerShellPath, $"-NoExit -File {CommandLine.Quote(context.Path)}", context.Dir, UseShellExecute: true, RunAsAdmin: true)
                : new LaunchSpec(context.Path, string.Empty, context.Dir, UseShellExecute: true, RunAsAdmin: true);
            actions.Add(new LaunchAction(LaunchActionKind.RunAsAdmin, "Run as administrator", spec) { HistoryPath = context.Path });
        }

        return actions;
    }

    private static LaunchAction OpenInVisualStudio(VisualStudio.VsInstallation vs, LaunchContext context, string name) =>
        new(LaunchActionKind.VisualStudio, name, new LaunchSpec(vs.DevenvPath, CommandLine.Quote(context.Path), context.Dir, UseShellExecute: false), VisualStudio: vs)
        {
            HistoryPath = context.Path,
        };

    private static LaunchAction FromRule(OpenWithRule rule, LaunchContext context)
    {
        var command = Environment.ExpandEnvironmentVariables(Placeholders.Expand(rule.Command, context));
        var arguments = Placeholders.Expand(rule.Args, context);
        var workingDir = rule.WorkingDir is { Length: > 0 } dir
            ? Environment.ExpandEnvironmentVariables(Placeholders.Expand(dir, context))
            : context.Dir;
        return new LaunchAction(LaunchActionKind.Rule, rule.Name, new LaunchSpec(command, arguments, workingDir, UseShellExecute: false))
        {
            HistoryPath = context.Path,
        };
    }
}
