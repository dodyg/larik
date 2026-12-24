# Shows that the gate rejects bad reports. Run after Invoke-Checks.ps1 has passed.
$ErrorActionPreference = 'Stop'
$reports = Join-Path (Split-Path $PSScriptRoot) 'artifacts/reports'
$tests = Join-Path $reports 'tests.trx'
$proofs = Join-Path $reports 'proofs.json'
$work = New-Item -ItemType Directory -Force (Join-Path $reports 'gate')

function Test-Rejected([string]$Name, [string]$TestReport, [string]$ProofReport) {
    $output = pwsh -NoProfile -File "$PSScriptRoot/Check-Reports.ps1" -TestReport $TestReport -ProofReport $ProofReport
    if ($LASTEXITCODE -eq 0) { Write-Host "Gate accepted: $Name"; exit 1 }
    Write-Host "Rejected as expected: $Name ($(@($output)[0]))"
}

function Edit-Copy([string]$Source, [string]$Name, [scriptblock]$Change) {
    $path = Join-Path $work $Name
    $text = Get-Content -Raw -LiteralPath $Source
    $changed = & $Change $text
    if ($changed -ceq $text) { Write-Host "The $Name fixture did not change."; exit 1 }
    Set-Content -LiteralPath $path -Value $changed
    $path
}

Test-Rejected 'no test report' (Join-Path $work 'absent.trx') $proofs
Test-Rejected 'no proof report' $tests (Join-Path $work 'absent.json')
Test-Rejected 'skipped test' (Edit-Copy $tests 'skipped.trx' { $args[0] -replace 'outcome="Passed"', 'outcome="NotExecuted"' }) $proofs
Test-Rejected 'required test absent' (Edit-Copy $tests 'renamed.trx' { $args[0] -replace 'Apply_stops_at_a_sequence_gap', 'Renamed' }) $proofs
Test-Rejected 'undecided proof' $tests (Edit-Copy $proofs 'skipped.json' { $args[0] -replace '"status":"proved"', '"status":"skipped"' })
Test-Rejected 'required proof absent' $tests (Edit-Copy $proofs 'renamed.json' { $args[0] -replace 'AcceptedRevisionAdvances', 'Renamed' })
exit 0
