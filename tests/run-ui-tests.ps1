# Runs the automated UI smoke tests inside the real WPF app (--ui-test) and reports the result.
# The test windows stay invisible and off-screen, so the run never touches the desktop. PNG snapshots of the
# main window (loaded and compare) and the animation editor are written to the shots folder for review.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File tests/run-ui-tests.ps1 [-Shots <dir>] [-Model <path>]
# -Model runs the same hidden tests on a real rig file (for example ModeloFinal.fbx) instead of Fox.glb.
param([string]$Shots = "", [string]$Model = "")
$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root "src\Chowme\bin\Release\net10.0-windows\Chowme.exe"
if (-not (Test-Path $exe)) {
    $exe = Join-Path $root "src\Chowme\bin\Release\net10.0-windows\win-x64\Chowme.exe"
}
if (-not (Test-Path $exe)) {
    $exe = Join-Path $root "build\publish\Chowme.exe"
}
if (-not (Test-Path $exe)) {
    Write-Error "Chowme.exe not found. Build the Windows app first."
    exit 2
}
if ([string]::IsNullOrWhiteSpace($Shots)) { $Shots = Join-Path $env:TEMP "chowme-ui-shots" }
Remove-Item -Recurse -Force $Shots -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $Shots | Out-Null
$out = Join-Path $env:TEMP "chowme-ui-test.txt"
Remove-Item $out -ErrorAction SilentlyContinue
$testArgs = @("--ui-test", "--ui-test-shots", "`"$Shots`"")
if (-not [string]::IsNullOrWhiteSpace($Model)) {
    if (-not (Test-Path $Model)) { Write-Error "Test model not found: $Model"; exit 2 }
    $testArgs += @("--ui-test-model", "`"$Model`"")
}
$process = Start-Process -FilePath $exe -ArgumentList $testArgs -PassThru -Wait
$lines = @()
if (Test-Path $out) { $lines = Get-Content $out }
$lines | ForEach-Object { Write-Output $_ }
$shotFiles = @(Get-ChildItem $Shots -Filter *.png -ErrorAction SilentlyContinue)
if ($shotFiles.Count -gt 0) {
    Write-Output ("Snapshots: " + $Shots)
    $shotFiles | ForEach-Object { Write-Output ("  " + $_.Name + " (" + $_.Length + " bytes)") }
}
if ($process.ExitCode -ne 0 -or ($lines -match "^FAIL").Count -gt 0 -or ($lines -match "^RESULT PASS").Count -eq 0) {
    Write-Output "UI tests FAILED (exit $($process.ExitCode))"
    exit 1
}
Write-Output "UI tests PASSED"
exit 0
