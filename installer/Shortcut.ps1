# Points the Start menu at the current version.
param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference = 'Stop'
$version = (Get-Content (Join-Path $Root 'current.txt') -Raw).Trim()
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'Larik.lnk'
$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($link)
$shortcut.TargetPath = Join-Path $Root "versions\$version\Larik.exe"
$shortcut.Save()
