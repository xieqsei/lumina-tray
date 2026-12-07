# 发布单文件夹版本（可直接拷到别的机器）
#   powershell -ExecutionPolicy Bypass -File scripts/publish.ps1
#   powershell -ExecutionPolicy Bypass -File scripts/publish.ps1 -SelfContained
param(
    [switch]$SelfContained
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "src/LuminaTray.App/LuminaTray.App.csproj"
$output = Join-Path $root "publish"

if (Test-Path $output) { Remove-Item $output -Recurse -Force }

$args = @(
    "publish", $project,
    "-c", "Release",
    "-r", "win-x64",
    "-o", $output,
    "--nologo"
)
$args += if ($SelfContained) { "--self-contained", "true" } else { "--self-contained", "false" }

Write-Host "dotnet $($args -join ' ')" -ForegroundColor Cyan
& dotnet @args
if ($LASTEXITCODE -ne 0) { throw "publish 失败，退出码 $LASTEXITCODE" }

$exe = Join-Path $output "LuminaTray.exe"
$size = [math]::Round(((Get-ChildItem $output -Recurse | Measure-Object Length -Sum).Sum / 1MB), 1)
Write-Host ""
Write-Host "输出目录: $output" -ForegroundColor Green
Write-Host "可执行文件: $exe"
Write-Host "总大小: ${size}MB"
Write-Host ""
Write-Host "提示: Windows App SDK 已随包自包含；非 -SelfContained 时需要目标机器装有 .NET 8 桌面运行时。" -ForegroundColor Yellow
