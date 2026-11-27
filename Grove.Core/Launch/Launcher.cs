using System.ComponentModel;
using System.Diagnostics;

namespace Grove.Core.Launch;

/// <summary>Starts <see cref="LaunchSpec"/>s and finds the tools the planner offers.</summary>
public static class Launcher
{
    private const int ErrorCancelled = 1223; // the user said no to the UAC prompt

    /// <summary>Starts the process. Returns null on success, or a message to show.</summary>
    public static string? Start(LaunchSpec spec)
    {
        var fileName = spec.FileName;
        var useShell = spec.UseShellExecute || spec.RunAsAdmin;
        var hideWindow = false;
        if (!useShell)
        {
            if (ExecutableResolver.Resolve(fileName) is { } resolved)
            {
                fileName = resolved;

                // Batch wrappers such as code.cmd would flash a console window otherwise.
                hideWindow = fileName.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                useShell = true; // not on PATH: let the shell try App Paths and file associations
            }
        }

        var start = new ProcessStartInfo(fileName)
        {
            Arguments = spec.Arguments,
            UseShellExecute = useShell,
            CreateNoWindow = hideWindow,
        };
        if (spec.WorkingDirectory is { } dir && Directory.Exists(dir))
        {
            start.WorkingDirectory = dir;
        }

        if (spec.RunAsAdmin)
        {
            start.Verb = "runas";
        }

        try
        {
            using var process = Process.Start(start);
            return null;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return "Cancelled.";
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return $"Could not start {Path.GetFileName(fileName)}: {ex.Message}";
        }
    }

    /// <summary>Code.exe next to the code.cmd on PATH, or a default install location.</summary>
    public static string? FindVsCode()
    {
        if (ExecutableResolver.Resolve("code") is { } cmd)
        {
            var exe = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(cmd)!, "..", "Code.exe"));
            return File.Exists(exe) ? exe : cmd;
        }

        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Microsoft VS Code", "Code.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft VS Code", "Code.exe"),
        ];
        return candidates.FirstOrDefault(File.Exists);
    }

    public static string? FindTerminal() => ExecutableResolver.Resolve("wt.exe");

    public static string FindPowerShell() => ExecutableResolver.Resolve("pwsh.exe") ?? "powershell.exe";
}

/// <summary>Finds a command on PATH the way cmd.exe does (PATHEXT for names without an extension).</summary>
public static class ExecutableResolver
{
    public static string? Resolve(string command, string? searchPath = null, string? pathExt = null)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        if (Path.IsPathFullyQualified(command) || command.Contains('\\', StringComparison.Ordinal) || command.Contains('/', StringComparison.Ordinal))
        {
            return File.Exists(command) ? Path.GetFullPath(command) : null;
        }

        var extensions = Path.HasExtension(command)
            ? [string.Empty]
            : (pathExt ?? Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD")
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var folders = (searchPath ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var folder in folders)
        {
            foreach (var extension in extensions)
            {
                try
                {
                    var candidate = Path.Combine(Environment.ExpandEnvironmentVariables(folder.Trim('"')), command + extension);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
                catch (ArgumentException)
                {
                    // Malformed PATH entry.
                }
            }
        }

        return null;
    }
}
