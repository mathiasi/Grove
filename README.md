# Grove

A Command Palette extension that launches files from a user-defined catalog (Launchy style) and
shows which git repo, worktree and branch each file lives in.

- `Grove/` – the Command Palette extension (MSIX-packaged COM server, generated from the
  Command Palette 0.11 "Create extension" template, SDK `Microsoft.CommandPalette.Extensions` 0.9.260303001).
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
dotnet test Grove.Core.Tests
```

## Deploy and reload

Either deploy from Visual Studio (**Build → Deploy Grove**, x64, Debug), or from a shell:

```powershell
dotnet build Grove\Grove.csproj -c Debug -p:Platform=x64
Get-Process Grove -ErrorAction SilentlyContinue | Stop-Process
Add-AppxPackage -Register "Grove\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\AppxManifest.xml"
```

Then in Command Palette type `Reload` and pick **Reload Command Palette extensions**.
Command Palette does not notice a re-registered package on its own, so reload after every deploy.

Stop `Grove.exe` before re-registering: the extension process keeps running while Command Palette
is open and locks its files.

To remove it: `Get-AppxPackage Grove | Remove-AppxPackage`.
