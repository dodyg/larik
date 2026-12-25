# Publishes the desktop app with Native AOT and fails on any trim or AOT diagnostic not accepted by member.
param([Parameter(Mandatory)][ValidateSet('win-x64', 'win-arm64')][string]$Rid)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
Set-Location $root
$output = Join-Path $root "artifacts/$Rid"
Remove-Item -LiteralPath $output -Recurse -Force -ErrorAction Ignore
# ILC is skipped when its inputs are unchanged, which would hide its diagnostics.
Remove-Item -LiteralPath (Join-Path $root "src/Larik.Desktop/obj/Release/net11.0/$Rid/native") -Recurse -Force -ErrorAction Ignore

$log = dotnet publish src/Larik.Desktop/Larik.Desktop.csproj -c Release -r $Rid --self-contained true -p:PublishAot=true -p:PublishTrimmed=true -o $output
$exit = $LASTEXITCODE
$log | Write-Host
if ($exit -ne 0) { exit $exit }

# Scripts run in a process of their own, which cannot be Native AOT. It ships as one file beside the app.
dotnet publish src/Larik.Scripting.Worker/Larik.Scripting.Worker.csproj -c Release -r $Rid --self-contained true -p:PublishSingleFile=true -p:DebugType=none -o (Join-Path $output 'scripts')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$accepted = Get-Content -Raw -LiteralPath "$PSScriptRoot/accepted-ilc-warnings.json" | ConvertFrom-Json
$unexpected = @(foreach ($line in ($log | Where-Object { $_ -match '\b(warning|error) [A-Z]+\d+' })) {
        $known = $accepted | Where-Object { $line.Contains("warning $($_.code): $($_.member)(") }
        if (-not $known) { $line }
    })
if ($unexpected.Count -gt 0) {
    Write-Host "Unaccepted publish diagnostics: $($unexpected.Count)"
    $unexpected | Write-Host
    exit 1
}
Write-Host "Publish diagnostics are all accepted: $(@($log -match 'analysis warning').Count)."
