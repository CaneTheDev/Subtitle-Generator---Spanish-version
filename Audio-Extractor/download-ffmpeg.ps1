# Download and extract official 64-bit FFmpeg binaries
# Run this once to bundle FFmpeg with the application

Write-Host "🔍 Checking for existing FFmpeg..." -ForegroundColor Cyan

$ffmpegFolder = Join-Path $PSScriptRoot "ffmpeg"
$ffmpegExe = Join-Path $ffmpegFolder "ffmpeg.exe"
$ffprobeExe = Join-Path $ffmpegFolder "ffprobe.exe"

if ((Test-Path $ffmpegExe) -and (Test-Path $ffprobeExe)) {
    Write-Host "✅ FFmpeg binaries already exist" -ForegroundColor Green
    
    # Check if 64-bit
    $versionOutput = & $ffmpegExe -version 2>&1 | Select-Object -First 3
    Write-Host "`nCurrent version:" -ForegroundColor Yellow
    $versionOutput | ForEach-Object { Write-Host "  $_" }
    
    $response = Read-Host "`nDo you want to re-download? (y/N)"
    if ($response -ne 'y' -and $response -ne 'Y') {
        Write-Host "✅ Using existing binaries" -ForegroundColor Green
        exit 0
    }
}

Write-Host "`n📥 Downloading latest 64-bit FFmpeg from gyan.dev..." -ForegroundColor Cyan

$zip = Join-Path $env:TEMP "ffmpeg-essentials.zip"
$tmp = Join-Path $env:TEMP "ffmpeg-extract"

try {
    # Download
    Invoke-WebRequest -Uri "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip" -OutFile $zip -UseBasicParsing
    
    Write-Host "📦 Extracting..." -ForegroundColor Cyan
    
    # Clean temp folder
    if (Test-Path $tmp) {
        Remove-Item -Recurse -Force $tmp
    }
    
    # Extract
    Expand-Archive -Path $zip -DestinationPath $tmp -Force
    
    # Create ffmpeg folder if needed
    if (-not (Test-Path $ffmpegFolder)) {
        New-Item -ItemType Directory -Path $ffmpegFolder | Out-Null
    }
    
    # Copy executables
    Write-Host "📋 Copying ffmpeg.exe and ffprobe.exe..." -ForegroundColor Cyan
    Get-ChildItem -Path $tmp -Recurse -Include "ffmpeg.exe","ffprobe.exe" | Copy-Item -Destination $ffmpegFolder -Force
    
    # Cleanup
    Remove-Item $zip, $tmp -Recurse -Force
    
    Write-Host "`n✅ FFmpeg downloaded successfully!" -ForegroundColor Green
    
    # Verify
    if ((Test-Path $ffmpegExe) -and (Test-Path $ffprobeExe)) {
        Write-Host "`n📊 Installed version:" -ForegroundColor Yellow
        & $ffmpegExe -version 2>&1 | Select-Object -First 3 | ForEach-Object { Write-Host "  $_" }
        
        $ffmpegSize = [math]::Round((Get-Item $ffmpegExe).Length / 1MB, 1)
        $ffprobeSize = [math]::Round((Get-Item $ffprobeExe).Length / 1MB, 1)
        Write-Host "`n📦 Binary sizes:" -ForegroundColor Yellow
        Write-Host "  ffmpeg.exe:  $ffmpegSize MB"
        Write-Host "  ffprobe.exe: $ffprobeSize MB"
    } else {
        Write-Host "❌ Error: Executables not found after extraction" -ForegroundColor Red
        exit 1
    }
    
} catch {
    Write-Host "❌ Error: $_" -ForegroundColor Red
    exit 1
}

Write-Host "`n✅ Ready! Run './dev' to build with bundled FFmpeg" -ForegroundColor Green
