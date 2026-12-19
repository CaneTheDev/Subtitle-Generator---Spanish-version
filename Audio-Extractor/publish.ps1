#!/usr/bin/env pwsh
# Publish script - creates production-ready distribution package

$ErrorActionPreference = "Stop"

Write-Host "📦 Publishing Audio Extractor - Production Distribution" -ForegroundColor Cyan
Write-Host "   This creates a fully optimized, self-contained package" -ForegroundColor Gray
Write-Host ""

# Use full path to dotnet
$dotnetPath = "$HOME\scoop\apps\dotnet-sdk\current\dotnet.exe"

if (-not (Test-Path $dotnetPath)) {
    Write-Host "❌ .NET SDK not found at: $dotnetPath" -ForegroundColor Red
    exit 1
}

# Determine architecture
$arch = [System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString().ToLowerInvariant()
$rid = "win-$arch"

Write-Host "🧹 Cleaning previous builds..." -ForegroundColor Cyan
& $dotnetPath clean --configuration Release --verbosity quiet

Write-Host "📦 Publishing for $rid..." -ForegroundColor Cyan
Write-Host ""

# Publish with full optimizations
& $dotnetPath publish `
    --configuration Release `
    --runtime $rid `
    --self-contained true `
    --property:PublishReadyToRun=true `
    --property:PublishSingleFile=false `
    --property:PublishTrimmed=false `
    --property:IncludeNativeLibrariesForSelfExtract=true `
    --verbosity normal

if ($LASTEXITCODE -ne 0) {
    Write-Host "❌ Publish failed!" -ForegroundColor Red
    exit $LASTEXITCODE
}

$publishPath = "bin\Release\net11.0-windows10.0.26100.0\$rid\publish"
$exePath = "$publishPath\AudioExtractor.exe"

if (Test-Path $exePath) {
    Write-Host ""
    Write-Host "✅ Publish successful!" -ForegroundColor Green
    
    # Calculate total size
    $totalSize = (Get-ChildItem -Path $publishPath -Recurse -File | Measure-Object -Property Length -Sum).Sum / 1MB
    $exeSize = (Get-Item $exePath).Length / 1MB
    
    Write-Host ""
    Write-Host "📊 Distribution Info:" -ForegroundColor Cyan
    Write-Host "   Executable: $($exeSize.ToString('F2')) MB" -ForegroundColor Gray
    Write-Host "   Total package: $($totalSize.ToString('F2')) MB" -ForegroundColor Gray
    Write-Host "   Location: $publishPath" -ForegroundColor Gray
    Write-Host ""
    
    Write-Host "✨ Optimizations included:" -ForegroundColor Green
    Write-Host "   ✓ ReadyToRun (AOT) compilation" -ForegroundColor Gray
    Write-Host "   ✓ Full JIT optimizations" -ForegroundColor Gray
    Write-Host "   ✓ Self-contained .NET runtime" -ForegroundColor Gray
    Write-Host "   ✓ Bundled FFmpeg binaries" -ForegroundColor Gray
    Write-Host ""
    
    Write-Host "📋 To distribute:" -ForegroundColor Yellow
    Write-Host "   1. Zip the entire publish folder" -ForegroundColor Gray
    Write-Host "   2. Users extract and run AudioExtractor.exe" -ForegroundColor Gray
    Write-Host "   3. No .NET installation required!" -ForegroundColor Gray
    Write-Host ""
    
    # Ask if user wants to launch
    $launch = Read-Host "🚀 Launch the published application? (y/N)"
    if ($launch -eq 'y' -or $launch -eq 'Y') {
        Start-Process -FilePath $exePath
        Write-Host "✅ Application launched!" -ForegroundColor Green
    }
    
    # Ask if user wants to open the folder
    $openFolder = Read-Host "📁 Open publish folder in Explorer? (y/N)"
    if ($openFolder -eq 'y' -or $openFolder -eq 'Y') {
        Start-Process explorer.exe -ArgumentList $publishPath
    }
} else {
    Write-Host "❌ Executable not found at: $exePath" -ForegroundColor Red
    exit 1
}
