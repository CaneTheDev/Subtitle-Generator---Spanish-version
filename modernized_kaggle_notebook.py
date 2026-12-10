# CELL 1: Install Stage 1 Dependencies (faster-whisper only)
# ----------------------------------------------------------

import sys
import subprocess
import logging

logging.basicConfig(level=logging.INFO, format="%(asctime)s - %(message)s", force=True)
logger = logging.getLogger(__name__)

logger.info("Installing faster-whisper...")
subprocess.run([sys.executable, "-m", "pip", "install", "-q", "faster-whisper"], check=True)

import ctranslate2
gpu_count = ctranslate2.get_cuda_device_count()
logger.info(f"✓ Ready! CUDA GPUs detected: {gpu_count}")

if gpu_count < 1:
    raise RuntimeError("No CUDA GPUs detected! Enable Settings > Accelerator > GPU T4 x2.")

 
# CELL 2: High-Recall Spanish Audio → Exact-Filename TV-Timed .srt + ZIP
# ----------------------------------------------------------------------

import av
import re
import gc
import time
import zipfile
import logging
import os
from pathlib import Path
from faster_whisper import WhisperModel

os.environ["PYTHONUNBUFFERED"] = "1"

INPUT_DIR = "/kaggle/input/audioset"
OUTPUT_DIR = "/kaggle/working/subtitles"
SUPPORTED_EXTENSIONS = {".ogg", ".opus", ".mp3", ".flac", ".m4a", ".wav"}

# Quality / Recall settings
MODEL_NAME = "large-v3"       # Best accuracy on soft/noisy TV dialogue (or "large-v3-turbo" for 2x speed)
USE_GENTLE_VAD = False        # False = Whisper hears 100% of audio (never drops soft dialogue)

Path(OUTPUT_DIR).mkdir(parents=True, exist_ok=True)

logging.basicConfig(
    level=logging.INFO,
    format="%(asctime)s - %(levelname)s - %(message)s",
    handlers=[
        logging.FileHandler(f"{OUTPUT_DIR}/transcription.log", mode="w"),
        logging.StreamHandler(),
    ],
    force=True,
)
logger = logging.getLogger(__name__)

def fmt_time(sec):
    ms_total = max(0, int(round(sec * 1000)))
    s_total, ms = divmod(ms_total, 1000)
    m_total, s = divmod(s_total, 60)
    h, m = divmod(m_total, 60)
    return f"{h:02d}:{m:02d}:{s:02d},{ms:03d}"

def find_audio_files(input_dir):
    root = Path(input_dir)
    if not root.exists():
        return []
    return sorted(
        p for p in root.rglob("*")
        if p.is_file() and p.suffix.lower() in SUPPORTED_EXTENSIONS
    )

def get_original_stem(audio_path: Path) -> str:
    """Recover exact UTF-8 original filename (with accents) from Ogg/Opus metadata."""
    try:
        with av.open(str(audio_path)) as container:
            sources = []
            if container.streams.audio:
                sources.append(container.streams.audio[0].metadata)
            sources.append(container.metadata)

            for meta in sources:
                lowered = {k.lower(): v for k, v in meta.items()}
                title = (lowered.get("title") or "").strip()
                if title:
                    return title.replace("/", "_").replace("\\", "_")
    except Exception:
        pass

    return audio_path.stem

def split_into_subtitle_cues(segments, max_chars=75, max_duration=5.5, pause_gap=0.45):
    cues = []
    for seg in segments:
        words = getattr(seg, "words", None)
        if not words:
            text = seg.text.strip()
            if text:
                cues.append((seg.start, seg.end, text))
            continue

        current_words = []

        def flush_current():
            if not current_words:
                return
            text = "".join(w.word for w in current_words).strip()
            text = re.sub(r"\s+", " ", text)
            if text:
                cues.append((current_words[0].start, current_words[-1].end, text))
            current_words.clear()

        for w in words:
            if current_words:
                prev = current_words[-1]
                gap = w.start - prev.end
                projected_text = "".join(x.word for x in current_words) + w.word
                projected_len = len(projected_text.strip())
                projected_dur = w.end - current_words[0].start
                prev_ended_sentence = prev.word.strip().endswith((".", "?", "!", "…"))

                if (
                    gap >= pause_gap
                    or (prev_ended_sentence and len("".join(x.word for x in current_words).strip()) >= 12)
                    or projected_len > max_chars
                    or projected_dur > max_duration
                ):
                    flush_current()

            current_words.append(w)

        flush_current()

    return cues

def transcribe_all():
    logger.info("=" * 60)
    logger.info(f"High-Recall Transcription ({MODEL_NAME}, Gentle VAD={USE_GENTLE_VAD})")
    logger.info("=" * 60)

    audio_files = find_audio_files(INPUT_DIR)
    logger.info(f"Found {len(audio_files)} audio file(s) in {INPUT_DIR}")

    if not audio_files:
        logger.warning(f"No audio files found! Checked: {sorted(SUPPORTED_EXTENSIONS)}")
        return

    model = None
    try:
        logger.info(f"Loading faster-whisper {MODEL_NAME}...")
        model = WhisperModel(MODEL_NAME, device="cuda", compute_type="float16")
        logger.info("✓ Model loaded")

        vad_params = (
            {
                "threshold": 0.20,             # Much more sensitive to soft dialogue/whispers
                "min_speech_duration_ms": 60,  # Keep short 1-word replies ("Sí", "Ven")
                "min_silence_duration_ms": 1500,
                "speech_pad_ms": 500,          # Pad edges so word starts/ends aren't clipped
            }
            if USE_GENTLE_VAD
            else None
        )

        for idx, audio_path in enumerate(audio_files, 1):
            file_name = get_original_stem(audio_path)
            logger.info(f"\n[{idx}/{len(audio_files)}] Processing: {audio_path.name}")
            if file_name != audio_path.stem:
                logger.info(f"  ↳ Restored original UTF-8 title: {file_name}")
            t0 = time.time()

            try:
                segments, info = model.transcribe(
                    str(audio_path),
                    language="es",
                    beam_size=5,
                    word_timestamps=True,
                    vad_filter=USE_GENTLE_VAD,
                    vad_parameters=vad_params,
                    condition_on_previous_text=False,  # Prevents dropped/looping windows
                    no_speech_threshold=0.85,          # Keeps quiet dialogue
                    log_prob_threshold=-1.2,
                )

                logger.info(
                    f"Language: {info.language} ({info.language_probability:.2%}), "
                    f"Duration: {info.duration / 60:.1f} min"
                )

                cues = split_into_subtitle_cues(segments)

                srt_path = Path(OUTPUT_DIR) / f"{file_name}.srt"
                with open(srt_path, "w", encoding="utf-8") as f:
                    for cue_idx, (start, end, text) in enumerate(cues, 1):
                        f.write(f"{cue_idx}\n{fmt_time(start)} --> {fmt_time(end)}\n{text}\n\n")

                logger.info(f"✓ Saved {len(cues)} cues in {time.time() - t0:.1f}s → {srt_path.name}")

            except Exception as e:
                logger.error(f"✗ Failed on {audio_path.name}: {e}")

        zip_path = Path("/kaggle/working/spanish_subtitles.zip")
        with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as zf:
            for srt_file in sorted(Path(OUTPUT_DIR).glob("*.srt")):
                zf.write(srt_file, arcname=srt_file.name)

        logger.info(f"\n✓ Packaged all subtitles → {zip_path}")

    finally:
        del model
        gc.collect()
        try:
            import torch
            torch.cuda.empty_cache()
        except ImportError:
            pass

if __name__ == "__main__":
    transcribe_all()
