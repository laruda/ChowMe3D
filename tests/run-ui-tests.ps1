# Runs the automated UI smoke tests inside the real WPF app (--ui-test) and reports the result.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File tests/run-ui-tests.ps1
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
$out = Join-Path $env:TEMP "chowme-ui-test.txt"
Remove-Item $out -ErrorAction SilentlyContinue
$process = Start-Process -FilePath $exe -ArgumentList "--ui-test" -PassThru -Wait
$lines = @()
if (Test-Path $out) { $lines = Get-Content $out }
$lines | ForEach-Object { Write-Output $_ }
if ($process.ExitCode -ne 0 -or ($lines -match "^FAIL").Count -gt 0 -or ($lines -match "^RESULT PASS").Count -eq 0) {
    Write-Output "UI tests FAILED (exit $($process.ExitCode))"
    exit 1
}
Write-Output "UI tests PASSED"
exit 0
