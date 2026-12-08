#!/usr/bin/env pwsh
# Simple debug runner that uses dotnet run for better error messages

$ErrorActionPreference = "Continue"

Write-Host "🚀 Running Audio Extractor with dotnet run (better error output)..." -ForegroundColor Cyan

# Ensure .NET is available
$env:PATH = "$HOME\scoop\shims;" + $env:PATH

# Run with dotnet - this gives better error messages
dotnet run --configuration Debug 2>&1 | Tee-Object -FilePath "runtime.log"

$exitCode = $LASTEXITCODE

if ($exitCode -ne 0) {
    Write-Host "`n❌ Application exited with code: $exitCode" -ForegroundColor Red
    Write-Host "📋 Runtime log saved to: runtime.log" -ForegroundColor Yellow
} else {
    Write-Host "`n✅ Application closed normally" -ForegroundColor Green
}

Write-Host "`n✋ Press any key to exit..." -ForegroundColor Cyan
$null = $Host.UI.RawUI.ReadKey("NoEcho,IncludeKeyDown")
