using System.Diagnostics;

namespace Grove.Core.Tests;

/// <summary>
/// A temp folder for building real git repos with the git on PATH, isolated from the user's
/// global and system git config.
/// </summary>
public sealed class GitSandbox : IDisposable
{
    private static readonly string[] IsolatedConfig =
    [
        "-c", "user.name=Grove Tests",
        "-c", "user.email=grove-tests@example.invalid",
        "-c", "init.defaultBranch=main",
        "-c", "core.autocrlf=false",
        "-c", "commit.gpgsign=false",
        "-c", "protocol.file.allow=always",
    ];

    private readonly TempDir _temp = new();

    public string Root => _temp.Path;

    public string Path(params string[] parts) => _temp.Combine(parts);

    /// <summary>Creates a file relative to the sandbox root.</summary>
    public string File(string relativePath, string content = "") => _temp.File(relativePath, content);

    /// <summary>Runs git in <paramref name="workingDir"/> (relative to the root) and returns trimmed stdout.</summary>
    public string Git(string workingDir, params string[] args)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = System.IO.Path.Combine(Root, workingDir),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in IsolatedConfig.Concat(args))
        {
            start.ArgumentList.Add(arg);
        }

        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_CONFIG_GLOBAL"] = System.IO.Path.Combine(Root, ".gitconfig-isolated");
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed in {workingDir}: {stderr.Result}");
        }

        return stdout.Result.Trim();
    }

    /// <summary>git init at <paramref name="relativePath"/> on branch main, with one commit containing <paramref name="files"/>.</summary>
    public string InitRepo(string relativePath, params string[] files)
    {
        Directory.CreateDirectory(Path(relativePath));
        Git(relativePath, "init", "-q");
        foreach (var file in files.DefaultIfEmpty("README.md"))
        {
            File(System.IO.Path.Combine(relativePath, file), file);
        }

        Git(relativePath, "add", "-A");
        Git(relativePath, "commit", "-q", "-m", "initial");
        return Path(relativePath);
    }

    public void Dispose() => _temp.Dispose();
}
