# Takes a signed package. The installed Larik verifies it; a refused package changes nothing.
param(
    [Parameter(Mandatory)][string]$Package,
    [string]$Root = (Join-Path $env:LOCALAPPDATA 'Programs\Larik'),
    [switch]$Rollback,
    [switch]$NoShortcut
)
$ErrorActionPreference = 'Stop'
$version = (Get-Content (Join-Path $Root 'current.txt') -Raw).Trim()
$exe = Join-Path $Root "versions\$version\Larik.exe"
$arguments = if ($Rollback) { @('rollback', "`"$Root`"") } else { @('update', "`"$Package`"", "`"$Root`"") }
$run = Start-Process $exe -ArgumentList $arguments -Wait -PassThru -NoNewWindow
if ($run.ExitCode -ne 0) { throw 'Nothing was changed.' }
if (-not $NoShortcut) { & (Join-Path $PSScriptRoot 'Shortcut.ps1') -Root $Root }
