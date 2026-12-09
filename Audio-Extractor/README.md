# Media Toolkit (Audio Extractor + Video Optimizer)

WinUI 3 application for extracting audio and optimizing video files for web playback and ASR (Automatic Speech Recognition).

## Features

### Audio Extractor
- Extract audio from video files in ASR-optimized formats
- Multiple audio track support with language detection
- Formats: Opus (smallest), MP3 (universal), FLAC (lossless)
- 16kHz mono output optimized for speech recognition

### Video Optimizer
- Batch video compression for universal TV/browser playback
- Intel Quick Sync hardware acceleration (H.264/H.265 QSV)
- CPU fallback with configurable speed/quality presets
- Real-time progress with encoding speed and ETA
- Smart audio handling (copy AAC, convert others)
- Resume capability (auto-skips completed files)

## Setup

### 1. Download FFmpeg (One-Time)

```powershell
./download-ffmpeg.ps1
```

This downloads the official 64-bit FFmpeg essentials build (~38MB compressed, 210MB extracted).

### 2. Build & Run

```powershell
./dev
```

## FFmpeg Details

- **Build**: FFmpeg 9.1 essentials (gyan.dev)
- **Size**: 105MB each (ffmpeg.exe + ffprobe.exe)
- **Includes**: H.264, H.265, Opus, MP3, AAC, Intel QSV, AMD AMF, NVIDIA NVENC
- **Benefits**: 64-bit with AVX2/SIMD optimizations (25-40% faster than 32-bit)

The essentials build has everything needed - full build adds unused libraries.

## Video Optimizer Presets

### Universal MP4 (H.264)
- Plays on **any browser** and **any TV** (100% compatibility)
- Core i5 QSV: ~3-5 min/episode, ~500-600 MB
- CPU fallback: ~8-12 min/episode, ~450-550 MB

### Compact Archive (H.265)
- Smallest files (~350-450 MB, 60-65% space savings)
- Works: Modern Smart TVs, VLC, Safari, phones
- Needs: Chrome/Firefox on PC need HEVC codec extension
- Core i5 QSV: ~4-6 min/episode
- CPU fallback: ~15-25 min/episode (overnight recommended)

## Resource Controls

- **CPU Speed**: VeryFast / Fast / Medium / Slow (CPU encoders only)
- **Thread Count**: Auto / 75% / 50% (reduce for cooler/quieter laptop)
- **Priority**: Below Normal (smooth PC use) / Normal (max speed)

## Workflow for Large Batches

1. Test with 1 episode first
2. Select entire season folder
3. Set output folder (default: `Optimized\` subfolder)
4. Click "Optimize Batch"
5. Can pause/resume anytime (skips completed files)

## Git Notes

- `ffmpeg/*.exe` excluded from git (~210MB total)
- Team members run `./download-ffmpeg.ps1` after clone
- All source code and scripts included

## Technical Stack

- WinUI 3 (.NET 11)
- Windows App SDK 2.7
- FFmpeg 9.1 essentials (64-bit)
- Intel Quick Sync (h264_qsv, hevc_qsv) when available
