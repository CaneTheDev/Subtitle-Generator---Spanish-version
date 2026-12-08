# Spanish Series Subtitle Generator Pipeline

A fast, end-to-end pipeline for turning Spanish TV series videos into natural, idiomatic English `.srt` subtitles:

1. **Local Audio Extraction (`Audio-Extractor/`)** — C# / WinUI 3 desktop app wrapping FFmpeg.

2. **Cloud GPU Transcription (Kaggle Notebook)** — `faster-whisper` (`large-v3`) converting `.ogg` audio into TV-timed Spanish `.srt` files.

3. **Local AI Translation (`Spanish-to-English/`)** — Go CLI calling Google's Gemini API directly with separator verification and multi-key rotation.

---

## 1. Where We Started (Last Year's Pipeline & Bottlenecks)

Last year's workflow relied on slow, manual steps and heavy CPU preprocessing:

* **Slow & crashing local converters:** Third-party GUI converters re-encoded full stereo MP3s slowly and frequently crashed on multi-track or slightly damaged `.mkv`/`.mp4` series files.

* **Heavy Kaggle CPU preprocessing:** Cell 2 converted MP3 → WAV using slow CPU-bound FFmpeg filters (`afftdn`, `loudnorm`, `acompressor`, `lowpass=f=4000`), loaded entire WAVs into RAM via `librosa`, and manually sliced/saved 5-minute chunks to disk. Cutting off frequencies above 4 kHz and aggressively denoising also hurt consonant clarity.

* **Slow sequential transcription:** `large-v3` ran sequentially across 5-minute WAV chunks (~20+ minutes per episode).

* **Weak local translation & manual copy-paste:** Small local/pipeline models produced literal, robotic translations that missed Spanish idioms and conversational tone. Thinking Kaggle couldn't call external APIs, `.srt` files were manually copy-pasted into Gemini in a browser.

---

## 2. Why We Use Frontier Cloud APIs (Gemini) Instead of Small Local LLMs

During rebuilding, we benchmarked top open-weight models that fit on Kaggle (`GPU T4 x2`) (`TranslateGemma-12B`, `Qwen3-14B`, `Mistral-Small-3.2-24B`).

**Takeaway:** Small quantized models (12B–24B) are good at *literal* word-for-word translation, **but they miss deeper cultural meaning, slang, euphemisms, and TV dialogue flow**—and frequently break subtitle alignment:

* *Example:* Spanish *"para estrenarme"* was translated literally by Qwen3 as *"to get my first look"*, whereas Gemini caught the real meaning (*"to take me for my first time"*).

* *TranslateGemma-12B* also struggled with strict `[ID]` batch formatting and looped on multi-line prompts.

**Recommended approach:** Run **Spanish audio → Spanish `.srt`** on Kaggle's free GPU (where open-source `faster-whisper` is already state-of-the-art), bring the `.srt` files back locally, and translate **Spanish `.srt` → English `.srt`** via a **direct Gemini API call** from the Go CLI.

---

## 3. Current Recommended Architecture (3 Stages)

```text
[Local Video (.mp4/.mkv)]
        │
        ▼  (1) C# WinUI 3 App (Audio-Extractor)
[16 kHz Mono .ogg (~8 MB / 23 min)]
        │
        ▼  (2) Kaggle GPU Notebook (2 Cells, faster-whisper large-v3)
[TV-Timed Spanish .srt (~400+ short cues)]
        │
        ▼  (3) Local Go CLI (Spanish-to-English + Gemini API)
[Natural Idiomatic English .srt]
```

---

### Stage 1: Local Audio Extraction (`Audio-Extractor/` — C# / .NET + WinUI 3)

Built directly in C# so there is no reliance on slow or crashing third-party converters.

* **Multi-track detection:** Uses `ffprobe` to inspect audio tracks and auto-select Spanish (`spa` / `es`) instead of accidentally ripping an English dub.

* **Crash-proof FFmpeg flags:** `-nostdin -y -err_detect ignore_err -vn -sn -dn` ignores corrupt packets, video streams, subtitles, and embedded MKV attachments.

* **Speech-optimized formats (`16 kHz Mono`):**

  Whisper internally downmixes to mono and resamples to 16 kHz (8 kHz cutoff) before transcribing. Extracting directly to 16 kHz Mono shrinks uploads 3×–6× with **zero ASR accuracy loss**:

  * **Opus (`.ogg`, 48 kbps)** *(Recommended Default)* — ~14–22 MB/hr (~7.9 MB for 23 min, ~22s extraction). Preserves crisp speech consonants at tiny upload sizes.

  * **MP3 (`.mp3`, 64 kbps)** — ~29 MB/hr, universal playback.

  * **FLAC (`.flac`)** — ~40–55 MB/hr, lossless archive quality.

  * *(Note: 16 kHz mono* `.ogg` *sounds flatter/less bright to human ears than original 48 kHz stereo video because frequencies above 8 kHz and stereo width are removed—speech models discard those anyway.)*

---

### Stage 2: Spanish Audio → Spanish `.srt` (Kaggle `GPU T4 x2` — 2 Cells)

The Kaggle notebook is stripped down to **2 cells** focused strictly on maximum Spanish transcription accuracy:

* **Cell 1:** Installs `faster-whisper` only (~15 seconds, no 4 GB `llama-cpp-python` build).

* **Cell 2:** Recursively reads `.ogg`/`.mp3`/`.flac`/`.m4a`/`.wav` from `/kaggle/input/audioset`, transcribes to `.srt`, and exports `/kaggle/working/spanish_subtitles.zip`.

#### Critical Transcription Lessons Learned

* **Do NOT use `BatchedInferencePipeline` with default VAD:** Default Silero VAD (`threshold=0.5`) silently removed nearly 8 minutes of quiet/music-backed TV dialogue in testing, and `BatchedInferencePipeline` grouped speech into 30–90 second paragraph blocks.

* **Use standard sequential `model.transcribe()` with `large-v3`:**

  * `vad_filter=False` (or optional gentle `threshold=0.20`) so **100% of dialogue reaches Whisper**—never dropping whispers or short 1-word replies.

  * `condition_on_previous_text=False` + `no_speech_threshold=0.85` to avoid skipping quiet scenes or looping.

  * `word_timestamps=True` + custom cue splitter (`max_chars=75`, `max_duration=5.5s`, `pause_gap=0.45s`) so output consists of clean, readable **1–5 second TV subtitle lines** (~400+ cues per 23-min episode in ~1.5–2 minutes).

---

### Stage 3: Spanish `.srt` → English `.srt` (`Spanish-to-English/` — Local Go CLI)

Runs locally against Google's Gemini Developer API using `.srt` files placed in `./input` and writes translated `.srt` files to `./output`.

#### Reliability & Alignment Safeguards

* **Chunk size = `80` entries:**

  * `25` entries/chunk wastes daily requests (~17 requests/episode).

  * `200` entries/chunk causes `"---"` separator drift, leaving untranslated Spanish lines behind.

  * `80` entries/chunk is the sweet spot (~5 requests per 400-cue episode).

* **Automatic separator verification + half-split:** After every Gemini response, `main.go` verifies that the returned `"---"` separator count matches the input count. If Gemini merges even 1 line, the chunk automatically splits in half (`40` + `40`) and retries—guaranteeing **zero untranslated Spanish leftovers**.

* **Multi-account key rotation:** Supports `GOOGLE_API_KEY` + `GOOGLE_API_KEY_2` in `.env` (must belong to **different Google Cloud projects/accounts** to double quota).

#### Gemini Model & Free-Tier Quota Math (Per Account / Across 2 Accounts)

> **Avoid retired/deprecated model IDs:** `gemini-2.5-flash` (retired Oct 2026) and `gemini-3.5-flash` (deprecated → routes to `3.6-flash` at 20 RPD).

> **Avoid `Gemma 4 31B/26B` for large chunks:** Despite 14.4K RPD, its `16K TPM` limit bottlenecks 80-line subtitle batches.

Assuming **80 entries/chunk (~5 requests per 23-minute episode)**:

| Model ID | RPM / Account | RPD (1 Acct → 2 Accts) | Episodes / Day (2 Accts) | Best Role |
| :--- | :---: | :---: | :---: | :--- |
| **`gemini-4-hydrogen`** | 5 | 20 → **40** | **~8 episodes/day** | Highest English quality & idioms |
| **`gemini-3.8-flash`** | 5 | 20 → **40** | **~8 episodes/day** | High-quality backup |
| **`gemini-3.6-flash`** | 5 | 20 → **40** | **~8 episodes/day** | High-quality backup |
| **`gemini-3.5-flash-lite`** | **15** | 500 → **1,000** | **~200 episodes/day** | **Primary high-volume workhorse** |
| **`gemini-3.1-flash-lite`** | **15** | 500 → **1,000** | **~200 episodes/day** | **Secondary high-volume workhorse** |

*Daily quotas reset at midnight Pacific Time (**9:00 AM WAT**).*

---

## 4. Quick Start Workflow

1. **Extract Audio (Windows):**

   Open `Audio-Extractor`, browse to your `.mp4`/`.mkv` episode, confirm the Spanish audio track, select **Opus (`.ogg`)**, and extract.

2. **Transcribe to Spanish `.srt` (Kaggle):**

   Upload the `.ogg` files to your Kaggle `audioset` dataset, enable **Internet: ON** and **Accelerator: GPU T4 x2**, run **Cell 1** then **Cell 2**, and download `spanish_subtitles.zip`.

3. **Translate to Natural English (Local Go CLI):**

   Unzip the Spanish `.srt` files into `Spanish-to-English/input/`, set `GOOGLE_API_KEY`, `GOOGLE_API_KEY_2`, and `GEMINI_MODEL` in `.env`, and run:

   ```powershell
   go run .
   ```

   Collect your finished English `.srt` files from `Spanish-to-English/output/`.
