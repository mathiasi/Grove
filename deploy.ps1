<#
.SYNOPSIS
    Builds Grove and updates the registered extension in place.

.DESCRIPTION
    Re-registering the package while Command Palette is running makes Command Palette add another
    copy of the extension (several "Grove" entries under Extensions, duplicated main-box rows).
    So this script only registers when Grove is not registered yet or Package.appxmanifest changed.
    Otherwise it stops Grove.exe, rebuilds the registered folder in place, and you reload extensions.

.PARAMETER Register
    Re-register even if the manifest did not change. Restart Command Palette afterwards.
#>
param([switch]$Register)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$output = Join-Path $root 'Grove\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64'
$manifest = Join-Path $output 'AppxManifest.xml'
$stamp = Join-Path $root 'Grove\obj\registered-manifest.sha256'

# The running extension locks its DLLs.
Get-Process Grove -ErrorAction SilentlyContinue | Stop-Process
Start-Sleep -Milliseconds 300

dotnet build (Join-Path $root 'Grove\Grove.csproj') -c Debug -p:Platform=x64 -v:minimal -nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

$hash = (Get-FileHash $manifest -Algorithm SHA256).Hash
$registered = Get-AppxPackage -Name Grove
$manifestChanged = -not (Test-Path $stamp) -or (Get-Content $stamp -Raw).Trim() -ne $hash

if ($Register -or -not $registered -or $manifestChanged) {
    Add-AppxPackage -Register $manifest -ForceApplicationShutdown
    Set-Content -Path $stamp -Value $hash
    if ($registered) {
        Write-Host 'Grove re-registered (manifest changed). Restart Command Palette (Quit from its tray icon, then start it) so it does not keep an old copy.' -ForegroundColor Yellow
    }
    else {
        Write-Host 'Grove registered. Command Palette loads it automatically.' -ForegroundColor Green
    }
}
else {
    Write-Host "Grove rebuilt in place. In Command Palette run 'Reload Command Palette extensions'." -ForegroundColor Green
}
