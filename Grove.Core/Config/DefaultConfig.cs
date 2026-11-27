namespace Grove.Core.Config;

/// <summary>The grove.json written on first run. Kept as text so it can carry comments.</summary>
public static class DefaultConfig
{
    public const string Json = """
        // Grove catalog. Changes are picked up as soon as you save this file.
        //
        // catalog: folders to index.
        //   path      folder to scan (environment variables such as %USERPROFILE% work)
        //   patterns  file patterns separated by ';' (e.g. "*.sln;*.slnx")
        //   depth     folder levels to descend; the count restarts at every git worktree root
        //   folders   "none" | "repoRoots" (each checkout and worktree folder) | "all" (every folder)
        //   exclude   full paths to leave out, including everything below them
        //
        // skipFolderNames: folder names never descended into, anywhere.
        //
        // openWith: extra ways to open files.
        //   Placeholders: {path} {dir} {worktree} {name} {repo} {branch}
        //   "default": true makes the rule replace Enter for matching files.
        {
          "catalog": [
            {
              "path": "D:\\src",
              "patterns": "*.sln;*.slnx",
              "depth": 10,
              "folders": "repoRoots",
              "exclude": []
            }
          ],
          "skipFolderNames": ["bin", "obj", "node_modules", ".git", ".vs", "packages"],
          "openWith": [
            {
              "pattern": "*.code-workspace",
              "name": "Open in VS Code",
              "command": "code",
              "args": "\"{path}\"",
              "default": true
            },
            {
              "pattern": "*.ps1",
              "name": "Run in Terminal",
              "command": "wt.exe",
              "args": "-d \"{dir}\" pwsh -NoExit -File \"{path}\""
            }
          ]
        }
        """;
}
