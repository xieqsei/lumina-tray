# Stop the running app, rebuild, optionally relaunch with a settings page.
# Usage: powershell -ExecutionPolicy Bypass -File tools/dev-run.ps1 [-Page time] [-Release]
param(
    [string]$Page,
    [switch]$Release,
    [switch]$NoLaunch
)

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "src/LuminaTray.App/LuminaTray.App.csproj"

Get-Process LuminaTray -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 700

$arguments = @("build", $project, "--nologo", "-v", "q")
if ($Release) { $arguments += @("-c", "Release") }

$output = & dotnet @arguments 2>&1
$errors = $output | Select-String -Pattern "error CS|error MSB"
if ($errors) {
    $errors | Select-Object -First 8
    exit 1
}
Write-Host "build ok"

if ($NoLaunch) { exit 0 }

$config = if ($Release) { "Release" } else { "Debug" }
$exe = Join-Path $root "src/LuminaTray.App/bin/$config/net8.0-windows10.0.19041.0/win-x64/LuminaTray.exe"

$launch = @()
if ($Page) { $launch += "--settings"; $launch += "--page=$Page" }

Start-Process $exe -ArgumentList $launch
Write-Host "launched $exe $($launch -join ' ')"
