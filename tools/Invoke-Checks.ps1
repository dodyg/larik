# Runs tests and proofs into fresh reports, then gates on them. Build Release first.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$reports = Join-Path $root 'artifacts/reports'
Remove-Item -LiteralPath $reports -Recurse -Force -ErrorAction Ignore
New-Item -ItemType Directory -Force $reports | Out-Null
Set-Location $root

dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release --no-build -- --report-trx --report-trx-filename tests.trx --results-directory $reports
$tests = $LASTEXITCODE

dotnet tool restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet dotnet-prove tests/Proofs/bin/Release/net11.0/Larik.Proofs.dll --report json > (Join-Path $reports 'proofs.json')
$proofs = $LASTEXITCODE

& "$PSScriptRoot/Check-Reports.ps1" -TestReport (Join-Path $reports 'tests.trx') -ProofReport (Join-Path $reports 'proofs.json')
if ($LASTEXITCODE -ne 0 -or $tests -ne 0 -or $proofs -ne 0) {
    Write-Host "Checks failed: tests exit $tests, proofs exit $proofs, gate exit $LASTEXITCODE."
    exit 1
}
