# Spanish to English Subtitle Translator

A Go application that uses Google Cloud Translation API to translate Spanish subtitles to English.

## Setup

### 1. Get Google AI API Key

This system uses Google's Gemini 2.5 Flash model - it's free with generous limits.

1. Go to [Google AI Studio](https://aistudio.google.com/apikey)
2. Sign in with your Google account
3. Click **Get API Key** or **Create API Key**
4. Copy your API key

**Cost:** Gemini has generous free tier limits suitable for subtitle translation.

### 2. Configure Environment

Create a `.env` file:

```bash
cp .env.example .env
```

Edit `.env` and add your API key:

```
GOOGLE_API_KEY=AIzaYourActualKeyHere
```

Optionally add a second API key for automatic rate limit fallback:
```
GOOGLE_API_KEY_2=AIzaYourSecondKeyHere
```

Optionally specify a different model:
```
GEMINI_MODEL=gemini-2.5-flash
```

**Available models:**
- `gemini-3.5-flash-lite` (default) - **Best for volume: 15 RPM (3x more!), 250K TPM, ~200 episodes/day**
- `gemini-3.1-flash-lite` (fallback) - **High-volume backup: 15 RPM, 250K TPM, ~200 episodes/day**
- `gemini-3.5-flash` - Latest stable (runs 3.6 internally), 5 RPM
- `gemini-4-hydrogen` - Best quality, but often high demand (5 RPM, 20 RPD limits)
- `gemini-3.8-flash` - Very latest, often unavailable due to high demand
- `gemini-2.5-flash` - Older but very stable, great fallback
- `gemini-2.5-flash-lite` - Lighter version, very stable  
- `gemini-flash-latest` - Always uses the latest stable Flash model

**Rate Limiting & Fallback Strategy:**
If you provide `GOOGLE_API_KEY_2`, the system will automatically:
1. Use the first key for requests
2. Switch to the second key when rate limits are hit
3. Rotate between keys to maximize throughput
4. Show timing information and which key is being used

**Model Fallback:**
If the primary model (e.g., `gemini-3.5-flash-lite`) is experiencing high demand:
1. Automatically switches to fallback model (`gemini-3.1-flash-lite` by default - same 15 RPM capacity!)
2. Logs the switch with clear messaging
3. Continues translation without manual intervention
4. Can override fallback with `GEMINI_FALLBACK_MODEL` env variable

### 3. Install Dependencies

```bash
go mod download
```

## Usage

### 1. Add Spanish Subtitles

Place your Spanish subtitle files in the `input/` directory. Supports:
- **`.txt`** - Plain text subtitles (without timestamps)
- **`.srt`** - Standard SRT subtitle files (with timestamps)

Example:
```
input/
  episode1.txt
  episode2.srt
  movie.srt
```

### 2. Run the Translator

**Option A: Use the development script (recommended)**

```powershell
.\dev.ps1
```

The script will:
- Check if `.env` file exists
- Verify Go is installed
- List files to be translated
- Run the translation
- Show results

**Option B: Run directly with Go**

```bash
go run main.go
```

**Option C: Build and run**

```bash
go build -o translator.exe
./translator.exe
```

### 3. Get Translated Files

Translated English subtitles will be in the `output/` directory with `_en` suffix added before the extension.

```
output/
  episode1_en.txt
  episode2_en.srt
  movie_en.srt
```

## How It Works

**For plain text files (`.txt`):**
1. Reads the file and splits it into chunks (~20 sentences per chunk)
2. Sends each chunk to Gemini 4 Hydrogen with instructions to translate Spanish to English
3. Preserves line breaks and structure
4. Uses movie/TV show appropriate tone and language
5. Writes translated text to `output/` directory

**For SRT files (`.srt`):**
1. Parses the SRT file to extract subtitle entries (index, timestamp, text)
2. Splits into chunks (~25 subtitle entries per chunk)
3. Sends subtitle text to Gemini with film/TV translation context
4. Preserves timestamps and maintains natural dialogue flow
5. Rebuilds the SRT file with original formatting
6. Writes to `output/` directory with same filename

## Notes

- **Default model**: `gemini-3.5-flash-lite` - Optimized for high volume (15 RPM, 250K TPM, ~200 episodes/day)
- **Fallback model**: `gemini-3.1-flash-lite` - Same high capacity (15 RPM, 250K TPM, ~200 episodes/day)
- **Auto-verification**: Checks separator count after each translation; auto-splits on mismatch
- **Smart chunking**: 80 entries/chunk (sweet spot for alignment accuracy, ~5 API calls/episode)
- Automatically switches to LOW thinking mode for Gemini 3/4 models (maximum speed)
- Free tier available with generous limits
- LLM understands movie/TV dialogue context for more natural translations
- Maintains tone, emotion, and cultural nuances
- **Smart retry timing**: 15s delay clears rate limit windows properly
- **Extended timeout**: 180s handles large chunks without premature timeouts
- Automatic retry on service unavailable errors (up to 3 attempts)
- **Model fallback**: Auto-switches between high-volume models (both 15 RPM)
- Dual API key support with automatic rotation on rate limits
- Empty files are skipped
- Original files in `input/` are not modified
- API key is excluded from git via `.gitignore`

## How Auto-Verification Works

1. **Sends chunk**: 80 subtitle entries joined with "---" separators
2. **Counts separators**: Verifies output has exact same count as input
3. **If mismatch detected**: Automatically splits chunk in half (40+40) and retries
4. **Recursive splitting**: Continues until all chunks align perfectly
5. **Result**: Zero untranslated Spanish text ever reaches output

Example:
```
Translating chunk 1/5 (80 entries)...
  ⚠ Chunk 1/5 mismatch: expected 79 separators, got 78
  → Auto-splitting chunk 1/5 (80 entries) into 40 + 40...
Translating chunk 1/5a (40 entries)...
  ✓ Chunk 1/5a separator count verified (39 separators)
Translating chunk 1/5b (40 entries)...
  ✓ Chunk 1/5b separator count verified (39 separators)
```

## Performance

**Example**: 394 subtitle entries
- **Chunks**: ~5 API requests (80 entries each)
- **Translation time**: ~25-40 seconds total
- **Auto-verification**: Catches and fixes any separator mismatches
- **Result**: 100% English output, zero Spanish remnants
- **Capacity**: ~200 episodes/day with `gemini-3.5-flash-lite` (15 RPM limit)

**Complete Pipeline** (23-minute video):
1. WinUI 3 C# app: Extract audio → 7.9 MB .ogg in 22 seconds
2. Kaggle T4 x2 (large-v3-turbo): Transcribe → 400 Spanish cues in 25 seconds
3. Local Go CLI (Gemini 3.5 Flash Lite): Translate → English .srt in 25-40 seconds

**Total**: ~72-87 seconds for complete subtitle generation with verified accuracy!
