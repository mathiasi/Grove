using Grove.Core.Catalog;
using Grove.Core.Config;
using Grove.Core.Git;
using Grove.Core.Index;
using Grove.Core.Launch;
using Grove.Core.VisualStudio;

namespace Grove.Core.Tests.Launch;

public class LaunchPlannerTests
{
    private static readonly VsInstallation Vs2026 = new("3d2f3dfe", "Visual Studio Professional 2026", new Version(18, 8), @"C:\VS18", @"C:\VS18\Common7\IDE\devenv.exe", false);
    private static readonly VsInstallation Vs2022 = new("aaaa1111", "Visual Studio Enterprise 2022", new Version(17, 14), @"C:\VS17", @"C:\VS17\Common7\IDE\devenv.exe", false);

    private static readonly LaunchEnvironment OneVs = new([Vs2026], null, @"C:\Code\Code.exe", @"C:\WindowsApps\wt.exe", @"C:\pwsh\pwsh.exe");

    private static readonly GitLocation Linked = new(@"D:\src\foo-wt\feature-x", @"D:\src\foo\.git\worktrees\feature-x", @"D:\src\foo\.git", "foo", WorktreeKind.Linked, "feature/x", null, null);

    private static LaunchContext Context(string path, GitLocation? location = null, ItemKind kind = ItemKind.File) =>
        LaunchContext.From(new IndexedItem(path, kind, DateTime.UtcNow, location?.WorktreeRoot, 0, ItemSource.Catalog), location);

    private static OpenWithRule Rule(string pattern, string name, string command, string args, bool isDefault = false, string? workingDir = null) =>
        new() { Pattern = pattern, Name = name, Command = command, Args = args, Default = isDefault, WorkingDir = workingDir };

    [Fact]
    public void Placeholders_expand_case_insensitively()
    {
        var context = Context(@"D:\src\foo-wt\feature-x\src\App.sln", Linked);

        var expanded = Placeholders.Expand("{PATH}|{dir}|{Worktree}|{name}|{repo}|{branch}|{unknown}", context);

        Assert.Equal(@"D:\src\foo-wt\feature-x\src\App.sln|D:\src\foo-wt\feature-x\src|D:\src\foo-wt\feature-x|App.sln|foo|feature/x|{unknown}", expanded);
    }

    [Fact]
    public void Placeholders_outside_git_fall_back_to_the_folder()
    {
        var context = Context(@"D:\tools\run.ps1");

        Assert.Equal(@"D:\tools||", Placeholders.Expand("{worktree}|{repo}|{branch}", context));
    }

    [Theory]
    [InlineData(@"D:\src\foo", "\"D:\\src\\foo\"")]
    [InlineData(@"D:\", "\"D:\\\\\"")]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData("", "\"\"")]
    public void Quote_follows_windows_argv_rules(string input, string expected)
    {
        Assert.Equal(expected, CommandLine.Quote(input));
    }

    [Fact]
    public void Solution_opens_in_the_preferred_visual_studio()
    {
        var actions = LaunchPlanner.Plan(Context(@"D:\src\foo-wt\feature-x\App.sln", Linked), [], OneVs);

        var enter = actions[0];
        Assert.Equal(LaunchActionKind.VisualStudio, enter.Kind);
        Assert.Equal("Open in Visual Studio Professional 2026 (18.8)", enter.Name);
        Assert.Equal(@"C:\VS18\Common7\IDE\devenv.exe", enter.Spec!.FileName);
        Assert.Equal("\"D:\\src\\foo-wt\\feature-x\\App.sln\"", enter.Spec.Arguments);
        Assert.Same(Vs2026, enter.VisualStudio);
        Assert.Equal(@"D:\src\foo-wt\feature-x\App.sln", enter.HistoryPath);
        Assert.DoesNotContain(actions.Skip(1), a => a.Kind == LaunchActionKind.VisualStudio);
    }

    [Fact]
    public void Other_visual_studio_installations_become_extra_actions()
    {
        var environment = OneVs with { VisualStudios = [Vs2026, Vs2022], PreferredVsInstanceId = "aaaa1111" };

        var actions = LaunchPlanner.Plan(Context(@"D:\src\App.slnx"), [], environment);

        Assert.Same(Vs2022, actions[0].VisualStudio);
        var other = Assert.Single(actions.Skip(1), a => a.Kind == LaunchActionKind.VisualStudio);
        Assert.Same(Vs2026, other.VisualStudio);
    }

    [Fact]
    public void Unknown_preferred_installation_falls_back_to_newest()
    {
        var environment = OneVs with { VisualStudios = [Vs2026, Vs2022], PreferredVsInstanceId = "gone" };

        Assert.Same(Vs2026, LaunchPlanner.Plan(Context(@"D:\src\App.sln"), [], environment)[0].VisualStudio);
    }

    [Fact]
    public void Solution_without_visual_studio_opens_with_the_shell()
    {
        var actions = LaunchPlanner.Plan(Context(@"D:\src\App.sln"), [], OneVs with { VisualStudios = [] });

        Assert.Equal(LaunchActionKind.ShellOpen, actions[0].Kind);
        Assert.True(actions[0].Spec!.UseShellExecute);
    }

    [Fact]
    public void Default_rule_replaces_enter_and_first_default_wins()
    {
        OpenWithRule[] rules =
        [
            Rule("*.txt", "Notepad", "notepad.exe", "{path}", isDefault: true),
            Rule("*.code-workspace", "Open in VS Code", "code", "\"{path}\"", isDefault: true),
            Rule("*.code-workspace;*.json", "Also default", "other.exe", "{name}", isDefault: true),
            Rule("*.CODE-WORKSPACE", "Inspect", "%WINDIR%\\inspect.exe", "--repo {repo} --branch {branch}", workingDir: "{worktree}"),
        ];

        var actions = LaunchPlanner.Plan(Context(@"D:\src\foo-wt\feature-x\Grove.code-workspace", Linked), rules, OneVs);

        Assert.Equal("Open in VS Code", actions[0].Name);
        Assert.Equal(LaunchActionKind.Rule, actions[0].Kind);
        Assert.Equal("code", actions[0].Spec!.FileName);
        Assert.Equal("\"D:\\src\\foo-wt\\feature-x\\Grove.code-workspace\"", actions[0].Spec!.Arguments);
        Assert.Equal(@"D:\src\foo-wt\feature-x", actions[0].Spec!.WorkingDirectory);
        Assert.Equal(["Also default", "Inspect"], actions.Where(a => a.Kind == LaunchActionKind.Rule).Skip(1).Select(a => a.Name));
        var inspect = actions.Single(a => a.Name == "Inspect").Spec!;
        Assert.Equal(Environment.ExpandEnvironmentVariables(@"%WINDIR%\inspect.exe"), inspect.FileName);
        Assert.Equal("--repo foo --branch feature/x", inspect.Arguments);
        Assert.Equal(@"D:\src\foo-wt\feature-x", inspect.WorkingDirectory);
        Assert.DoesNotContain(actions, a => a.Name == "Notepad");
    }

    [Fact]
    public void Default_rule_beats_the_built_in_visual_studio_rule()
    {
        var actions = LaunchPlanner.Plan(Context(@"D:\src\App.sln"), [Rule("*.sln", "Rider", "rider64.exe", "{path}", isDefault: true)], OneVs);

        Assert.Equal("Rider", actions[0].Name);
    }

    [Fact]
    public void Git_items_get_worktree_actions_and_branch_copy()
    {
        var actions = LaunchPlanner.Plan(Context(@"D:\src\foo-wt\feature-x\src\App.sln", Linked), [], OneVs);

        var explorer = actions.Single(a => a.Kind == LaunchActionKind.Explorer);
        Assert.Equal("Open worktree in Explorer", explorer.Name);
        Assert.Equal("\"D:\\src\\foo-wt\\feature-x\"", explorer.Spec!.Arguments);
        var terminal = actions.Single(a => a.Kind == LaunchActionKind.Terminal);
        Assert.Equal(@"C:\WindowsApps\wt.exe", terminal.Spec!.FileName);
        Assert.Equal("-d \"D:\\src\\foo-wt\\feature-x\"", terminal.Spec.Arguments);
        Assert.Equal("Open worktree in VS Code", actions.Single(a => a.Kind == LaunchActionKind.VsCode).Name);
        Assert.Equal(@"D:\src\foo-wt\feature-x\src\App.sln", actions.Single(a => a.Kind == LaunchActionKind.CopyPath).CopyText);
        Assert.Equal("feature/x", actions.Single(a => a.Kind == LaunchActionKind.CopyBranch).CopyText);
        Assert.DoesNotContain(actions, a => a.Kind == LaunchActionKind.RunAsAdmin);
    }

    [Fact]
    public void Items_outside_git_use_their_folder_and_have_no_branch()
    {
        var actions = LaunchPlanner.Plan(Context(@"D:\tools\bin\setup.exe"), [], OneVs);

        Assert.Equal(LaunchActionKind.ShellOpen, actions[0].Kind);
        Assert.Equal("Open folder in Explorer", actions.Single(a => a.Kind == LaunchActionKind.Explorer).Name);
        Assert.Equal("-d \"D:\\tools\\bin\"", actions.Single(a => a.Kind == LaunchActionKind.Terminal).Spec!.Arguments);
        Assert.DoesNotContain(actions, a => a.Kind == LaunchActionKind.CopyBranch);
        var admin = actions.Single(a => a.Kind == LaunchActionKind.RunAsAdmin).Spec!;
        Assert.True(admin.RunAsAdmin);
        Assert.Equal(@"D:\tools\bin\setup.exe", admin.FileName);
    }

    [Fact]
    public void Detached_head_has_no_branch_to_copy()
    {
        var detached = Linked with { Branch = null, DetachedSha = "1a2b3c4" };

        Assert.DoesNotContain(LaunchPlanner.Plan(Context(@"D:\src\foo-wt\feature-x\App.sln", detached), [], OneVs), a => a.Kind == LaunchActionKind.CopyBranch);
    }

    [Fact]
    public void Scripts_run_as_administrator_through_powershell()
    {
        var admin = LaunchPlanner.Plan(Context(@"D:\tools\deploy.ps1"), [], OneVs).Single(a => a.Kind == LaunchActionKind.RunAsAdmin).Spec!;

        Assert.Equal(@"C:\pwsh\pwsh.exe", admin.FileName);
        Assert.Equal("-NoExit -File \"D:\\tools\\deploy.ps1\"", admin.Arguments);
        Assert.True(admin.RunAsAdmin);
    }

    [Fact]
    public void Folder_items_open_with_the_shell_and_ignore_file_rules()
    {
        var actions = LaunchPlanner.Plan(Context(@"D:\src\foo-wt\feature-x", Linked, ItemKind.Folder), [Rule("*", "Everything", "x.exe", "{path}", isDefault: true)], OneVs);

        Assert.Equal(LaunchActionKind.ShellOpen, actions[0].Kind);
        Assert.Equal(@"D:\src\foo-wt\feature-x", actions[0].Spec!.FileName);
        Assert.DoesNotContain(actions, a => a.Kind is LaunchActionKind.Rule or LaunchActionKind.RunAsAdmin);
    }

    [Fact]
    public void Missing_tools_are_not_offered()
    {
        var actions = LaunchPlanner.Plan(Context(@"D:\src\App.sln"), [], OneVs with { VsCodePath = null, TerminalPath = null });

        Assert.DoesNotContain(actions, a => a.Kind is LaunchActionKind.VsCode or LaunchActionKind.Terminal);
    }

    [Fact]
    public void Resolver_searches_path_with_pathext()
    {
        using var temp = new TempDir();
        var cmd = temp.File(@"bin\code.cmd");
        var exe = temp.File(@"other\tool.exe");
        var searchPath = $"{temp.Combine("missing")};{temp.Combine("bin")};\"{temp.Combine("other")}\"";

        Assert.Equal(cmd, ExecutableResolver.Resolve("code", searchPath, ".EXE;.CMD"), ignoreCase: true);
        Assert.Equal(exe, ExecutableResolver.Resolve("tool.exe", searchPath, ".EXE;.CMD"), ignoreCase: true);
        Assert.Null(ExecutableResolver.Resolve("nope", searchPath, ".EXE;.CMD"));
        Assert.Equal(exe, ExecutableResolver.Resolve(exe), ignoreCase: true);
    }
}
