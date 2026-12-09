#!/usr/bin/env pwsh
# Dev script to build and run the unpackaged Audio Extractor application

$ErrorActionPreference = "Stop"

# Kill any running instances first
Write-Host "🛑 Checking for running instances..." -ForegroundColor Cyan
$runningProcesses = Get-Process -Name "AudioExtractor" -ErrorAction SilentlyContinue
if ($runningProcesses) {
    Write-Host "   Stopping $($runningProcesses.Count) running instance(s)..." -ForegroundColor Yellow
    $runningProcesses | Stop-Process -Force
    Start-Sleep -Milliseconds 500
    Write-Host "   ✓ Stopped" -ForegroundColor Green
} else {
    Write-Host "   No running instances found" -ForegroundColor Gray
}

Write-Host "🔨 Building Audio Extractor (unpackaged)..." -ForegroundColor Cyan

# Use full path to dotnet
$dotnetPath = "$HOME\scoop\apps\dotnet-sdk\current\dotnet.exe"

if (-not (Test-Path $dotnetPath)) {
    Write-Host "❌ .NET SDK not found at: $dotnetPath" -ForegroundColor Red
    exit 1
}

# Clean and build
& $dotnetPath clean --configuration Debug --verbosity quiet
& $dotnetPath build --configuration Debug

if ($LASTEXITCODE -ne 0) {
    Write-Host "❌ Build failed!" -ForegroundColor Red
    exit $LASTEXITCODE
}

Write-Host "✅ Build successful!" -ForegroundColor Green
Write-Host "🚀 Launching application..." -ForegroundColor Cyan

# Find the executable
$arch = [System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString().ToLowerInvariant()
$exePath = "bin\Debug\net11.0-windows10.0.26100.0\win-$arch\AudioExtractor.exe"

if (Test-Path $exePath) {
    Write-Host "📍 Starting: $exePath" -ForegroundColor Green
    
    # Launch directly - no MSIX registration needed!
    Start-Process -FilePath $exePath
    
    Write-Host "✅ Application launched!" -ForegroundColor Green
} else {
    Write-Host "❌ Executable not found at: $exePath" -ForegroundColor Red
    exit 1
}
