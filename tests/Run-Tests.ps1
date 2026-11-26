# Builds Anvil Aide and its tests, then runs them. Tests use captures and FakeDevice only: they never send input to an emulator.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tests\Run-Tests.ps1
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$out = Join-Path $project 'build\next'
& (Join-Path $project 'Build.ps1') -OutputDirectory $out -Test
$exe = Join-Path $project 'build\AnvilAide.Tests.exe'
$log = Join-Path $project 'build\test.log'
& $exe $project *> $log
$code = $LASTEXITCODE
Get-Content -LiteralPath $log | Where-Object { $_ -notmatch '^PASS ' }
Write-Output "Full log: $log"
if ($code -ne 0) { throw "Tests failed (exit code $code). See $log" }
