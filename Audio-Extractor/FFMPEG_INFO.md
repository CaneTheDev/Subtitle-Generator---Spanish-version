# FFmpeg Integration

This app bundles 64-bit FFmpeg executables for optimal performance.

## Setup (One-Time)

Run this script once to download the official 64-bit FFmpeg binaries:

```powershell
./download-ffmpeg.ps1
```

This downloads `ffmpeg.exe` and `ffprobe.exe` (~100MB each) into the `ffmpeg\` folder.

## How it Works

1. **Bundled binaries** - The build automatically copies `ffmpeg\*.exe` to the output folder
2. **Priority lookup** - `FFmpegLocator` checks for bundled binaries first, falls back to system PATH
3. **64-bit performance** - 25-40% faster than 32-bit, includes Intel Quick Sync support

## Benefits

✅ **No internet needed** - Works offline after initial download  
✅ **Known good version** - Official build from gyan.dev  
✅ **64-bit optimized** - AVX2, SIMD, and hardware acceleration  
✅ **Intel Quick Sync** - Hardware H.264/HEVC encoding on Core i5+  
✅ **Portable** - App carries its own FFmpeg, no system install needed

## File Structure

```
Audio-Extractor/
├── ffmpeg/
│   ├── ffmpeg.exe   (~100MB, downloaded via script)
│   └── ffprobe.exe  (~100MB, downloaded via script)
├── download-ffmpeg.ps1  (run this once)
└── bin/Debug/.../
    ├── AudioExtractor.exe
    ├── ffmpeg/
    │   ├── ffmpeg.exe  (auto-copied from above)
    │   └── ffprobe.exe (auto-copied from above)
```

## Git

The `.gitignore` excludes `ffmpeg/*.exe` to avoid committing large binaries.  
Team members run `./download-ffmpeg.ps1` after cloning.

## Alternative: System FFmpeg

If you don't run the download script, the app falls back to system PATH.  
However, this may use an older or 32-bit version with reduced performance.
