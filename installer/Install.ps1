# First installation, per user. Run it from a package folder you trust; updates are verified, this is not.
param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][string]$Version,
    [string]$Root = (Join-Path $env:LOCALAPPDATA 'Programs\Larik'),
    # The publisher's ECDSA public key. Without it this installation takes no updates.
    [string]$PublisherKey,
    [switch]$NoShortcut
)
$ErrorActionPreference = 'Stop'
if (-not [version]::TryParse($Version, [ref]$null)) { throw "Not a version: $Version" }
if (Test-Path (Join-Path $Root 'current.txt')) { throw "Larik is already installed in $Root. Use Update.ps1." }
$target = Join-Path $Root "versions\$Version"
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item (Join-Path $Package '*') $target -Recurse -Force
if ($PublisherKey) { Copy-Item $PublisherKey (Join-Path $Root 'publisher.pem') }
Set-Content (Join-Path $Root 'current.txt') $Version -NoNewline
Set-Content (Join-Path $Root 'larik-install.txt') 'Larik program folder. Projects are never kept here.'
if (-not $NoShortcut) { & (Join-Path $PSScriptRoot 'Shortcut.ps1') -Root $Root }
