#!/usr/bin/env pwsh
# Development script to run the Spanish to English subtitle translator

# Script configuration
$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

# Colors for output
function Write-ColorOutput($ForegroundColor) {
    $fc = $host.UI.RawUI.ForegroundColor
    $host.UI.RawUI.ForegroundColor = $ForegroundColor
    if ($args) {
        Write-Output $args
    }
    $host.UI.RawUI.ForegroundColor = $fc
}

function Write-Header {
    param($Message)
    Write-Host ""
    Write-ColorOutput Cyan "======================================"
    Write-ColorOutput Cyan $Message
    Write-ColorOutput Cyan "======================================"
    Write-Host ""
}

function Write-Success {
    param($Message)
    Write-ColorOutput Green "✓ $Message"
}

function Write-Info {
    param($Message)
    Write-ColorOutput Yellow "→ $Message"
}

function Write-Error-Message {
    param($Message)
    Write-ColorOutput Red "✗ $Message"
}

# Change to script directory
Set-Location $PSScriptRoot

Write-Header "Spanish to English Subtitle Translator"

# Check if .env file exists
if (-not (Test-Path ".env")) {
    Write-Error-Message ".env file not found!"
    Write-Info "Please create a .env file with your Google API key"
    Write-Info "Example: cp .env.example .env"
    Write-Host ""
    Write-Info "Then edit .env and add:"
    Write-Host "  GOOGLE_API_KEY=your_actual_api_key_here"
    Write-Host ""
    exit 1
}

# Check if input directory exists and has files
if (-not (Test-Path "input")) {
    Write-Info "Creating input directory..."
    New-Item -ItemType Directory -Path "input" -Force | Out-Null
    Write-Success "Input directory created"
}

$inputFiles = Get-ChildItem -Path "input" -File -Filter "*.txt" -ErrorAction SilentlyContinue
$inputFiles += Get-ChildItem -Path "input" -File -Filter "*.srt" -ErrorAction SilentlyContinue

if ($inputFiles.Count -eq 0) {
    Write-Info "No .txt or .srt files found in input directory"
    Write-Host ""
    Write-Info "Please add your Spanish subtitle files to the input/ folder"
    Write-Host ""
    exit 0
}

Write-Success "Found $($inputFiles.Count) file(s) to translate:"
foreach ($file in $inputFiles) {
    Write-Host "  - $($file.Name)"
}
Write-Host ""

# Check if output directory exists
if (-not (Test-Path "output")) {
    Write-Info "Creating output directory..."
    New-Item -ItemType Directory -Path "output" -Force | Out-Null
    Write-Success "Output directory created"
}

# Check if Go is installed
try {
    $goVersion = go version 2>$null
    Write-Success "Go installed: $goVersion"
} catch {
    Write-Error-Message "Go is not installed or not in PATH"
    Write-Info "Please install Go from https://go.dev/dl/"
    exit 1
}

# Ensure dependencies are downloaded
Write-Info "Checking dependencies..."
go mod download 2>&1 | Out-Null
if ($LASTEXITCODE -eq 0) {
    Write-Success "Dependencies ready"
} else {
    Write-Error-Message "Failed to download dependencies"
    exit 1
}

# Build the application
Write-Header "Building Application"
Write-Info "Compiling translator..."

try {
    go build -o translator.exe
    
    if ($LASTEXITCODE -ne 0) {
        Write-Error-Message "Build failed"
        exit 1
    }
    
    Write-Success "Build complete: translator.exe"
} catch {
    Write-Error-Message "Build error: $_"
    exit 1
}

# Run the translator
Write-Header "Starting Translation"
Write-Host ""

try {
    & ".\translator.exe"
    
    if ($LASTEXITCODE -eq 0) {
        Write-Host ""
        Write-Header "Translation Complete!"
        
        # Show output files
        $outputFiles = Get-ChildItem -Path "output" -File -Filter "*.txt" -ErrorAction SilentlyContinue
        $outputFiles += Get-ChildItem -Path "output" -File -Filter "*.srt" -ErrorAction SilentlyContinue
        
        if ($outputFiles.Count -gt 0) {
            Write-Success "Translated files in output/ directory:"
            foreach ($file in $outputFiles) {
                Write-Host "  - $($file.Name)"
            }
        }
        Write-Host ""
    } else {
        Write-Error-Message "Translation failed with exit code $LASTEXITCODE"
        exit 1
    }
} catch {
    Write-Error-Message "An error occurred: $_"
    exit 1
}
