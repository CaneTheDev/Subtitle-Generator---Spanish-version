#!/usr/bin/env pwsh
# Run script that properly registers and launches the WinUI app

$ErrorActionPreference = "Stop"

Write-Host "🔨 Building Audio Extractor..." -ForegroundColor Cyan

# Use full path to dotnet
$dotnetPath = "$HOME\scoop\apps\dotnet-sdk\current\dotnet.exe"

if (-not (Test-Path $dotnetPath)) {
    Write-Host "❌ .NET SDK not found at: $dotnetPath" -ForegroundColor Red
    exit 1
}

# Build first
& $dotnetPath build --configuration Debug

if ($LASTEXITCODE -ne 0) {
    Write-Host "❌ Build failed!" -ForegroundColor Red
    exit $LASTEXITCODE
}

Write-Host "✅ Build successful!" -ForegroundColor Green
Write-Host "🚀 Running application with dotnet run (handles MSIX registration)..." -ForegroundColor Cyan

# Use dotnet run which properly handles WinUI packaged apps
& $dotnetPath run --no-build --configuration Debug

Write-Host "`n✋ Application closed. Press any key to exit..." -ForegroundColor Cyan
$null = $Host.UI.RawUI.ReadKey("NoEcho,IncludeKeyDown")
