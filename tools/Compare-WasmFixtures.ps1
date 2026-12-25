# Builds the protocol fixtures for WebAssembly, runs them in Node and compares them with the committed
# desktop output, which the L03 tests hold the desktop build to. Needs the wasm-tools workload and Node.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$output = Join-Path $root 'artifacts/wasm-fixtures'
Remove-Item -LiteralPath $output -Recurse -Force -ErrorAction Ignore
dotnet publish "$root/tools/WasmFixtures/Larik.WasmFixtures.csproj" -c Release -o $output
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Copy-Item -LiteralPath "$root/tools/WasmFixtures/main.mjs" -Destination "$output/wwwroot"
$lines = node "$output/wwwroot/main.mjs"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$found = $lines | Where-Object { $_.StartsWith('FIXTURE ') } | Select-Object -First 1
$wasm = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($found.Substring(8)))
$desktop = [IO.File]::ReadAllText("$root/tests/Larik.Tests/L03/fixtures/protocol.json")
if ($wasm -cne $desktop) { Write-Host 'WebAssembly and desktop fixtures differ.'; exit 1 }
Write-Host "WebAssembly matches the desktop fixtures: $($wasm.Length) characters."
