# Fails unless every registered test passed and every registered proof has its expected verdict.
# Missing, skipped, undecided or extra failing results all fail the gate.
param(
    [Parameter(Mandatory)][string]$TestReport,
    [Parameter(Mandatory)][string]$ProofReport,
    [string]$Register = "$PSScriptRoot/../tests/required-checks.json"
)
$ErrorActionPreference = 'Stop'
$problems = [System.Collections.Generic.List[string]]::new()
$required = Get-Content -Raw -LiteralPath $Register | ConvertFrom-Json -AsHashtable

if (-not (Test-Path -LiteralPath $TestReport)) {
    $problems.Add("Test report is missing: $TestReport")
}
else {
    [xml]$trx = Get-Content -Raw -LiteralPath $TestReport
    $names = @{}
    foreach ($test in $trx.TestRun.TestDefinitions.UnitTest) {
        $names[$test.id] = "$($test.TestMethod.className).$($test.TestMethod.name)"
    }
    $seen = @{}
    foreach ($result in $trx.TestRun.Results.UnitTestResult) {
        $seen[$names[$result.testId]] = $true
        if ($result.outcome -ne 'Passed') {
            $problems.Add("Test $($result.testName) is $($result.outcome)")
        }
    }
    foreach ($name in $required.tests) {
        if (-not $seen.ContainsKey($name)) { $problems.Add("Required test did not run: $name") }
    }
}

if (-not (Test-Path -LiteralPath $ProofReport)) {
    $problems.Add("Proof report is missing: $ProofReport")
}
else {
    $report = Get-Content -Raw -LiteralPath $ProofReport | ConvertFrom-Json -AsHashtable
    if (-not $report -or $report.error) { $problems.Add("Proof run failed: $($report.error)") }
    $verdicts = @{}
    foreach ($check in @($report.checks)) {
        $verdicts[$check.signature] = $check.status
        $expected = $required.proofs[$check.signature]
        if ($check.status -ne 'proved' -and $check.status -ne $expected) {
            $problems.Add("Proof $($check.signature) is $($check.status)")
        }
    }
    foreach ($signature in $required.proofs.Keys) {
        if ($verdicts[$signature] -ne $required.proofs[$signature]) {
            $problems.Add("Required proof $signature is '$($verdicts[$signature])', expected '$($required.proofs[$signature])'")
        }
    }
}

if ($problems.Count -gt 0) {
    $problems | ForEach-Object { Write-Host $_ }
    exit 1
}
Write-Host "Checks passed: $($required.tests.Count) registered tests, $($required.proofs.Count) registered proofs."
