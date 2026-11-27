# Grove

[![CI](https://github.com/mathiasi/Grove/actions/workflows/ci.yml/badge.svg)](https://github.com/mathiasi/Grove/actions/workflows/ci.yml)

A Command Palette extension that launches files from a user-defined catalog (Launchy style) and
shows which git repo, worktree and branch each file lives in.

CI (`.github/workflows/ci.yml`) runs on every push to `main` and on pull requests. On a Windows
runner it runs the Grove.Core tests, builds the extension for x64 and ARM64, and uploads the x64
build as an artifact. That artifact is an unsigned folder layout you can register with Developer Mode
on.

- `Grove/` – the Command Palette extension (MSIX-packaged COM server, generated from the
  Command Palette 0.11 "Create extension" template). It uses SDK `Microsoft.CommandPalette.Extensions`
  0.12.260812002, which works with Command Palette 0.13 and later. The SDK must not be newer than the
  installed Command Palette.
- `Grove.Core/` – catalog scanning, git classification, index, search and open-with rules.
  No Command Palette dependency.
- `Grove.Core.Tests/` – xUnit tests that build real git repos and worktrees in temp folders.

## Prerequisites

- .NET 10 SDK, Windows SDK 10.0.26100, git on PATH (tests use it).
- **Developer Mode** on: Settings → System → For developers → Developer Mode.
  Registering an unsigned, loose-file package needs it.

## Build and test

```powershell
dotnet build Grove.sln -c Debug -p:Platform=x64
dotnet test --project Grove.Core.Tests
```

Tests run on Microsoft.Testing.Platform (opted in via `global.json`), which .NET 10's `dotnet test`
requires for xUnit v3.

## Configuration

`%LOCALAPPDATA%\Grove\grove.json` holds the catalog, skipped folder names and open-with rules.
It is created with defaults on first run and documented by comments at the top. Grove reloads it
whenever it is saved. The manifest disables MSIX file-system write virtualization
(`desktop6:FileSystemWriteVirtualization` + `unvirtualizedResources`) so this is the real folder,
visible to editors outside the package. That is fine for sideloading but would need justification
for the Store.

## Deploy and reload

```powershell
.\deploy.ps1
```

What the script does:
- Stops `Grove.exe`, which locks its DLLs while Command Palette is open.
- Builds `Grove\bin\x64\Debug\…`. The registered package runs straight from that folder, so the build updates it in place.
- Registers the package only the first time, or when `Package.appxmanifest` changed. Pass `-Register` to force it.

Then:
- **Rebuilt in place:** in Command Palette type `Reload` and pick **Reload Command Palette extensions**.
- **Re-registered:** restart Command Palette (Quit from its tray icon, then start it again).

Re-registering while Command Palette runs makes it add another copy of the extension and keep the old one. You'd see several "Grove" entries under Settings → Extensions, and duplicated rows. A restart clears them. Visual Studio's **Build → Deploy** re-registers too.

## Troubleshooting

`%LOCALAPPDATA%\Grove\grove.log` records index refreshes, launches that fell back to starting a new
process, and for every Visual Studio switch: what the Running Object Table showed, whether the
solution matched, and which focus step worked. Windows refuses a plain `SetForegroundWindow` from
the extension process; borrowing Command Palette's input state (`AttachThreadInput`) while it is
still in front is what succeeds.

To remove it: `Get-AppxPackage Grove | Remove-AppxPackage`.

## Using it

Top-level commands in Command Palette:

| Command | What it does |
|---|---|
| **Grove** | Search everything indexed. Every word must match the file name, repo, worktree, branch or a folder name, so `foo feature-x` finds Foo.sln in the feature-x worktree. |
| **Grove: Browse by repo** | Repo → its worktrees (branch, main/worktree) → files. Items outside git are under "Not in git". |
| **Grove: Refresh index** | Full rescan in the background. |
| **Grove: Edit catalog** | Opens grove.json. |

- **Quickest way in:** give the **Grove** command a hotkey (and/or an alias such as `g`) under Command Palette settings → Extensions → Grove. The hotkey opens Command Palette straight on the Grove page.
- **Main search box (off by default):** turn on **Show Grove matches in the main search box** in Grove's settings to get up to three Grove rows when you type in Command Palette's main search box. They only appear when a word matches a file name. The rows can't show tags, so their title and subtitle spell out main/worktree and the branch. Command Palette lists them in its "Fallbacks" section and orders that section itself.
- **Order:** results are sorted by last launched through Grove. After that come items whose file name matches the query, then the most recently modified.
- **Same file name in several places:** the title gets the last part of the branch (`Foo.sln · reuseConnection`, `Foo.sln · main` for the main checkout).
- **Enter:**
  - the first matching open-with rule marked `"default": true`
  - otherwise, for `.sln`/`.slnx`, the preferred Visual Studio
  - otherwise the Windows default handler.

  If that exact solution is already open in Visual Studio, Grove switches to that window instead of starting another instance. This works through the Running Object Table, so an elevated Visual Studio can't be seen and gets a new instance.
- **Context menu:** other Visual Studio installations (when there are several), other matching rules, the worktree or folder in Explorer, Terminal or VS Code, copy path, copy branch, and run as administrator for executables and scripts.

The settings page (Command Palette settings → Extensions → Grove) has three settings:

- **Include Visual Studio recent solutions:** adds solutions from VS's recent list even outside the catalog folders, plus the same solution in the repo's other worktrees. This is on by default.
- **Preferred Visual Studio:** which installation opens solutions.
- **Show Grove matches in the main search box:** off by default, see above.

## How the index stays fresh

- **On first run:** a full scan, done on a below-normal priority thread. It is saved to `%LOCALAPPDATA%\Grove\index.json` and shown immediately on later starts.
- **When the Grove page opens** (at most every 30 s), a few hundred timestamp reads, about 10 ms:
  - each worktree's `HEAD`: a branch switch is picked up without a rescan
  - each worktree's git `index`: checkout, pull, commit or add rescans just that worktree
  - each repo's `.git\worktrees` folder: new or removed worktrees
  - each catalog root: a new clone triggers a full rescan.
- **Full rescan:** every 2 hours, at startup if the cache is older than 6 hours, when grove.json's catalog changes, and on **Refresh**. This catches new untracked files and changes in folders outside git.

There is deliberately no recursive file watcher on the catalog folders. Build output churn in a tree of
~300k folders would be delivered to Grove only to be thrown away, the watcher buffer overflows during large
builds, and it would not cover worktrees outside the catalog folders.

On `D:\src` at depth 10 (302k folders, 9,930 items, 382 worktree roots) a full build takes about 10 s warm,
a page-open check about 10 ms, and a search keystroke under 3 ms.
