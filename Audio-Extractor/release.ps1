#!/usr/bin/env pwsh
# Production Release script - builds optimized version ready for distribution

$ErrorActionPreference = "Stop"

Write-Host "🚀 Building Audio Extractor - RELEASE (Optimized)" -ForegroundColor Cyan
Write-Host "   This build includes:" -ForegroundColor Gray
Write-Host "   • Full JIT optimizations" -ForegroundColor Gray
Write-Host "   • ReadyToRun AOT compilation" -ForegroundColor Gray
Write-Host "   • Dead code elimination" -ForegroundColor Gray
Write-Host "   • Optimized runtime performance" -ForegroundColor Gray
Write-Host ""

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

# Use full path to dotnet
$dotnetPath = "$HOME\scoop\apps\dotnet-sdk\current\dotnet.exe"

if (-not (Test-Path $dotnetPath)) {
    Write-Host "❌ .NET SDK not found at: $dotnetPath" -ForegroundColor Red
    exit 1
}

# Clean and build in Release configuration
Write-Host "🧹 Cleaning previous builds..." -ForegroundColor Cyan
& $dotnetPath clean --configuration Release --verbosity quiet

# Determine architecture
$arch = [System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString().ToLowerInvariant()
$rid = "win-$arch"

Write-Host "🔨 Building Release configuration for $rid..." -ForegroundColor Cyan
& $dotnetPath build --configuration Release --runtime $rid --verbosity normal

if ($LASTEXITCODE -ne 0) {
    Write-Host "❌ Build failed!" -ForegroundColor Red
    exit $LASTEXITCODE
}

Write-Host ""
Write-Host "✅ Release build successful!" -ForegroundColor Green

# Find the executable
$arch = [System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString().ToLowerInvariant()
$exePath = "bin\Release\net11.0-windows10.0.26100.0\win-$arch\AudioExtractor.exe"

if (Test-Path $exePath) {
    $exeSize = (Get-Item $exePath).Length / 1MB
    Write-Host "📦 Executable: $exePath ($($exeSize.ToString('F2')) MB)" -ForegroundColor Green
    Write-Host ""
    Write-Host "🚀 Launching optimized application..." -ForegroundColor Cyan
    
    # Launch the Release build
    Start-Process -FilePath $exePath
    
    Write-Host "✅ Release application launched!" -ForegroundColor Green
    Write-Host ""
    Write-Host "💡 To distribute, copy the entire folder:" -ForegroundColor Yellow
    Write-Host "   bin\Release\net11.0-windows10.0.26100.0\win-$arch\" -ForegroundColor Yellow
} else {
    Write-Host "❌ Executable not found at: $exePath" -ForegroundColor Red
    exit 1
}
