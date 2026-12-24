# Removes the program only. Projects, backups and preferences stay where they are.
param(
    [string]$Root = (Join-Path $env:LOCALAPPDATA 'Programs\Larik'),
    [switch]$NoShortcut
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path (Join-Path $Root 'larik-install.txt'))) { throw "No Larik installation in $Root." }
$versions = Join-Path $Root 'versions'
if (Test-Path $versions) { Remove-Item $versions -Recurse -Force }
foreach ($name in 'current.txt', 'previous.txt', 'publisher.pem', 'larik-install.txt') {
    $path = Join-Path $Root $name
    if (Test-Path $path) { Remove-Item $path -Force }
}
if (-not (Get-ChildItem $Root -Force)) { Remove-Item $Root }
if (-not $NoShortcut) {
    $link = Join-Path ([Environment]::GetFolderPath('Programs')) 'Larik.lnk'
    if (Test-Path $link) { Remove-Item $link -Force }
}
