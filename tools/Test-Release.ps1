# Blocks a release on anything not shown: an unchecked task, a run without passed evidence,
# an invariant without a required test, or a target that was never run.
param(
    [string]$Matrix,
    [string]$Register,
    [string]$Plan,
    [string]$Root = (Split-Path $PSScriptRoot)
)
$ErrorActionPreference = 'Stop'
if (-not $Matrix) { $Matrix = Join-Path $Root 'tests/Release/matrix.json' }
if (-not $Register) { $Register = Join-Path $Root 'tests/Release/register.json' }
if (-not $Plan) { $Plan = Join-Path $Root 'IMPLEMENTATION-PLAN.md' }
$blockers = [Collections.Generic.List[string]]::new()

foreach ($line in Get-Content $Plan) {
    if ($line -match '^- \[ \] ([PDOUR]\d\d)\b') { $blockers.Add("task $($Matches[1]) is not signed off") }
}

$data = Get-Content $Matrix -Raw | ConvertFrom-Json
if (@($data.targets).Count -eq 0 -or @($data.runs).Count -eq 0) { $blockers.Add('the matrix lists no targets or runs') }
foreach ($target in $data.targets) {
    if (-not ($data.runs | Where-Object target -eq $target)) { $blockers.Add("no runs for $target") }
}
foreach ($run in $data.runs) {
    if ($run.status -ne 'passed') { $blockers.Add("$($run.target) $($run.id): $($run.status)") }
    elseif (-not $run.evidence -or -not (Test-Path (Join-Path $Root $run.evidence) -PathType Leaf)) {
        $blockers.Add("$($run.target) $($run.id): passed without evidence")
    }
}

$required = (Get-Content (Join-Path $Root 'tests/required-checks.json') -Raw | ConvertFrom-Json).tests
$rows = @(Get-Content $Register -Raw | ConvertFrom-Json)
foreach ($id in 1..13 | ForEach-Object { 'I{0:d2}' -f $_ }) {
    $row = $rows | Where-Object id -eq $id
    if (-not $row -or @($row.tests).Count -eq 0) { $blockers.Add("$id has no test"); continue }
    foreach ($test in $row.tests) {
        if ($required -notcontains $test) { $blockers.Add("$id names a test that is not required: $test") }
    }
}

if ($blockers.Count) {
    $blockers | ForEach-Object { Write-Host "blocked: $_" }
    Write-Host "Release blocked: $($blockers.Count) items."
    exit 1
}
Write-Host 'Release gate passed.'
