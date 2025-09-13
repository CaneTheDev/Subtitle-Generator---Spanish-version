"""
How to Use the Multilingual Audio to Subtitle Generator

This script provides comprehensive instructions on how to use the subtitle generator
that converts audio files in multiple languages to subtitle files (.srt format).

The process involves three main steps:
1. Installing dependencies
2. Processing audio files (converting and splitting)
3. Transcribing audio and generating subtitles

This system is designed to run on Kaggle for optimal performance with GPU acceleration.
While optimized for Spanish in this implementation, it can be easily adapted for other languages.
"""

# Cell 1: Installing Dependencies
# --------------------------------
# Copy and paste this code into the first cell of your Kaggle notebook

import os
import logging
import subprocess

# Force unbuffered output for immediate console logging
os.environ["PYTHONUNBUFFERED"] = "1"

# Define output directory for logging
OUTPUT_DIR = "/kaggle/working/subtitles"

# Create output directory
os.makedirs(OUTPUT_DIR, exist_ok=True)

# Set up logging
log_file = os.path.join(OUTPUT_DIR, "install.log")
logging.basicConfig(
    level=logging.INFO,
    format='%(asctime)s - %(levelname)s - %(message)s',
    handlers=[
        logging.FileHandler(log_file, mode='w'),  # Clear previous logs
        logging.StreamHandler()  # Console output
    ],
    force=True  # Ensure handlers are applied
)
logger = logging.getLogger(__name__)
logger.info("Logging initialized for installation process")

# Verify log file creation
if os.path.exists(log_file):
    logger.info(f"Log file created: {log_file}")
else:
    logger.error(f"Failed to create log file: {log_file}")
    raise FileNotFoundError(f"Log file {log_file} could not be created")

def install_dependencies():
    """Install required Python packages and FFmpeg"""
    logger.info("Starting dependency installation")
    
    # List of Python packages to install
    packages = ["faster-whisper", "librosa", "soundfile", "numpy"]
    for package in packages:
        logger.info(f"Installing package: {package}")
        try:
            subprocess.run(["pip", "install", package, "--no-cache-dir"], check=True, capture_output=True)
            logger.info(f"Successfully installed package: {package}")
        except subprocess.CalledProcessError as e:
            logger.error(f"Failed to install package {package}: {e.stderr.decode()}")
            raise
    
    # Install FFmpeg
    logger.info("Installing FFmpeg")
    try:
        subprocess.run(["apt-get", "update"], check=True, capture_output=True)
        logger.info("Successfully updated apt-get package lists")
        subprocess.run(["apt-get", "install", "-y", "ffmpeg"], check=True, capture_output=True)
        logger.info("Successfully installed FFmpeg")
    except subprocess.CalledProcessError as e:
        logger.error(f"Failed to install FFmpeg: {e.stderr.decode()}")
        raise

    logger.info("Dependency installation completed")

if __name__ == "__main__":
    logger.info("Executing Cell 1: Dependency Installation")
    install_dependencies()
    logger.info("Cell 1 execution completed")


# Cell 2: Audio Processing
# ------------------------
# Copy and paste this code into the second cell of your Kaggle notebook

import os
import glob
import subprocess
from pathlib import Path
import librosa
import soundfile as sf
import logging

# Force unbuffered output for immediate console logging
os.environ["PYTHONUNBUFFERED"] = "1"

# Define directories
INPUT_DIR = "/kaggle/input/audioset"
OUTPUT_DIR = "/kaggle/working/subtitles"
TEMP_DIR = "/kaggle/working/temp"
# HF_TOKEN = "your_huggingface_token_here"  # Uncomment and add your Hugging Face token if needed

# Create directories
os.makedirs(OUTPUT_DIR, exist_ok=True)
os.makedirs(TEMP_DIR, exist_ok=True)

# Set up logging
log_file = os.path.join(OUTPUT_DIR, "audio_processing.log")
logging.basicConfig(
    level=logging.INFO,
    format='%(asctime)s - %(levelname)s - %(message)s',
    handlers=[
        logging.FileHandler(log_file, mode='w'),  # Clear previous logs
        logging.StreamHandler()  # Console output
    ],
    force=True  # Ensure handlers are applied
)
logger = logging.getLogger(__name__)
logger.info("Logging initialized for audio processing")

# Verify log file creation
if os.path.exists(log_file):
    logger.info(f"Log file created: {log_file}")
else:
    logger.error(f"Failed to create log file: {log_file}")
    raise FileNotFoundError(f"Log file {log_file} could not be created")

def convert_mp3_to_wav(input_file, output_file):
    """Convert MP3 to WAV with enhanced audio processing using FFmpeg"""
    logger.info(f"Converting MP3 to WAV: {input_file}")
    cmd = [
        "ffmpeg",
        "-i", input_file,
        "-vn",  # No video
        "-acodec", "pcm_s16le",  # PCM 16-bit little-endian
        "-ar", "16000",  # 16kHz sample rate
        "-ac", "1",  # Mono
        "-filter:a", "highpass=f=200,lowpass=f=4000,afftdn=nf=-35,acompressor=threshold=-21dB:ratio=4:attack=5:release=50,loudnorm=I=-16:TP=-1.5:LRA=11",
        output_file
    ]
    logger.info(f"Applying FFmpeg filters: highpass=f=200,lowpass=f=4000,afftdn=nf=-35,acompressor=threshold=-21dB:ratio=4:attack=5:release=50,loudnorm=I=-16:TP=-1.5:LRA=11")
    try:
        result = subprocess.run(cmd, check=True, capture_output=True, text=True)
        logger.info(f"Successfully converted to WAV: {output_file}")
        logger.debug(f"FFmpeg output: {result.stderr}")
    except subprocess.CalledProcessError as e:
        logger.error(f"Failed to convert {input_file}: {e.stderr.decode()}")
        raise

def split_audio(input_file, chunk_length=300):
    """Split WAV file into chunks (default 5 minutes)"""
    logger.info(f"Splitting WAV file: {input_file}")
    try:
        audio, sr = librosa.load(input_file, sr=16000, mono=True)
        logger.info(f"Loaded audio: {input_file} (sample rate: {sr})")
        samples_per_chunk = int(chunk_length * sr)
        chunks = []
        
        # Use clean stem (remove '_temp' from WAV filename)
        file_stem = Path(input_file).stem.replace("_temp", "")
        for i in range(0, len(audio), samples_per_chunk):
            chunk = audio[i:i + samples_per_chunk]
            chunk_file = os.path.join(TEMP_DIR, f"chunk_{file_stem}_{i//samples_per_chunk}.wav")
            sf.write(chunk_file, chunk, sr)
            chunks.append((chunk_file, i/sr))
            logger.info(f"Created chunk: {chunk_file} (start time: {i/sr:.2f}s)")
        
        logger.info(f"Split {input_file} into {len(chunks)} chunks")
        return chunks
    except Exception as e:
        logger.error(f"Failed to split audio {input_file}: {str(e)}")
        raise

def process_audio_files():
    """Process all MP3 files in INPUT_DIR"""
    logger.info("Starting audio processing")
    
    # Find all MP3 files
    mp3_files = glob.glob(os.path.join(INPUT_DIR, "*.mp3"))
    logger.info(f"Found {len(mp3_files)} MP3 files in {INPUT_DIR}")
    
    if not mp3_files:
        logger.warning("No MP3 files found in input directory")
        return
    
    for mp3_file in mp3_files:
        logger.info(f"Processing MP3: {mp3_file}")
        
        # Convert to WAV
        wav_file = os.path.join(TEMP_DIR, f"{Path(mp3_file).stem}_temp.wav")
        convert_mp3_to_wav(mp3_file, wav_file)
        
        # Split into chunks
        split_audio(wav_file)
        
        logger.info(f"Completed processing for {mp3_file}")

    logger.info("Audio processing completed")

if __name__ == "__main__":
    logger.info("Executing Cell 2: Audio Processing")
    process_audio_files()
    logger.info("Cell 2 execution completed")


# Cell 3: Transcription and Subtitle Generation
# ---------------------------------------------
# Copy and paste this code into the third cell of your Kaggle notebook

import os
import glob
from pathlib import Path
from faster_whisper import WhisperModel
import datetime
import logging
import time

# Force unbuffered output for immediate console logging
os.environ["PYTHONUNBUFFERED"] = "1"

# Define directories
OUTPUT_DIR = "/kaggle/working/subtitles"
TEMP_DIR = "/kaggle/working/temp"
# HF_TOKEN = "your_huggingface_token_here"  # Uncomment and add your Hugging Face token if needed

# Create directories
os.makedirs(OUTPUT_DIR, exist_ok=True)
os.makedirs(TEMP_DIR, exist_ok=True)

# Set up logging
log_file = os.path.join(OUTPUT_DIR, "transcription.log")
logging.basicConfig(
    level=logging.INFO,
    format='%(asctime)s - %(levelname)s - %(message)s',
    handlers=[
        logging.FileHandler(log_file, mode='w'),  # Clear previous logs
        logging.StreamHandler()  # Console output
    ],
    force=True  # Ensure handlers are applied
)
logger = logging.getLogger(__name__)
logger.info("Logging initialized for transcription and SRT generation")

# Verify log file creation
if os.path.exists(log_file):
    logger.info(f"Log file created: {log_file}")
else:
    logger.error(f"Failed to create log file: {log_file}")
    raise FileNotFoundError(f"Log file {log_file} could not be created")

def transcribe_chunk(model, chunk_file, chunk_index):
    """Transcribe a single audio chunk"""
    logger.info(f"Transcribing chunk {chunk_index}: {chunk_file}")
    try:
        segments, _ = model.transcribe(chunk_file, language="es", beam_size=5)  # For Spanish
    # To use with other languages, change "es" to the appropriate language code:
    # segments, _ = model.transcribe(chunk_file, language="en", beam_size=5)  # For English
    # segments, _ = model.transcribe(chunk_file, language="fr", beam_size=5)  # For French
    # Refer to Whisper language codes for supported languages
        transcriptions = [(seg.start, seg.end, seg.text) for seg in segments]
        logger.info(f"Completed transcription for chunk {chunk_index} with {len(transcriptions)} segments")
        return transcriptions
    except Exception as e:
        logger.error(f"Failed to transcribe chunk {chunk_index} ({chunk_file}): {str(e)}")
        raise

def format_srt_time(seconds):
    """Format time for SRT file"""
    logger.debug(f"Formatting time: {seconds:.2f}s")
    try:
        td = datetime.timedelta(seconds=seconds)
        hours, remainder = divmod(td.seconds, 3600)
        minutes, seconds = divmod(remainder, 60)
        milliseconds = int(td.microseconds / 1000)
        formatted_time = f"{hours:02d}:{minutes:02d}:{seconds:02d},{milliseconds:03d}"
        logger.debug(f"Formatted time {seconds:.2f}s to {formatted_time}")
        return formatted_time
    except Exception as e:
        logger.error(f"Failed to format time {seconds}: {str(e)}")
        raise

def generate_srt(transcriptions, output_file):
    """Generate SRT file from transcriptions"""
    logger.info(f"Generating SRT file: {output_file}")
    try:
        with open(output_file, "w", encoding="utf-8") as f:
            for i, (start, end, text) in enumerate(transcriptions, 1):
                f.write(f"{i}\n")
                f.write(f"{format_srt_time(start)} --> {format_srt_time(end)}\n")
                f.write(f"{text.strip()}\n\n")
        logger.info(f"Successfully generated SRT file {output_file} with {len(transcriptions)} entries")
    except Exception as e:
        logger.error(f"Failed to generate SRT file {output_file}: {str(e)}")
        raise

def transcribe_and_generate():
    """Transcribe audio chunks and generate SRT files"""
    logger.info("Starting transcription and SRT generation")
    
    # Initialize Whisper model
    logger.info("Loading Whisper model (large-v3)")
    try:
        model = WhisperModel("large-v3", device="cuda", compute_type="float16")
        logger.info("Successfully loaded Whisper model")
    except Exception as e:
        logger.error(f"Failed to load Whisper model: {str(e)}")
        raise
    
    # Find all WAV files in TEMP_DIR
    wav_files = glob.glob(os.path.join(TEMP_DIR, "*_temp.wav"))
    logger.info(f"Found {len(wav_files)} WAV files in {TEMP_DIR}")
    
    if not wav_files:
        logger.warning("No WAV files found in temporary directory")
        return
    
    for wav_file in wav_files:
        logger.info(f"Processing WAV file: {wav_file}")
        
        # Debug: List all files in TEMP_DIR
        temp_files = glob.glob(os.path.join(TEMP_DIR, "*"))
        logger.debug(f"Files in TEMP_DIR: {temp_files}")
        
        # Find corresponding chunks (match chunk naming from Cell 2)
        file_stem = Path(wav_file).stem.replace("_temp", "")  # Remove '_temp' for chunk matching
        chunk_files = glob.glob(os.path.join(TEMP_DIR, f"chunk_{file_stem}_*.wav"))
        chunk_files.sort()
        logger.info(f"Found {len(chunk_files)} chunks for {wav_file}")
        
        if not chunk_files:
            logger.warning(f"No chunks found for {wav_file}. Skipping transcription.")
            # Clean up temp WAV file
            os.remove(wav_file)
            logger.info(f"Removed temporary WAV file: {wav_file}")
            continue
        
        # Transcribe all chunks
        all_transcriptions = []
        for chunk_index, chunk_file in enumerate(chunk_files, 1):
            try:
                # Extract offset from chunk filename (e.g., chunk_cesser16 Episodio 13_0.wav)
                offset = float(Path(chunk_file).stem.split('_')[-1]) * 300
                logger.info(f"Calculated offset for chunk {chunk_index}: {offset:.2f}s")
                transcriptions = transcribe_chunk(model, chunk_file, chunk_index)
                adjusted_transcriptions = [(start + offset, end + offset, text) 
                                        for start, end, text in transcriptions]
                all_transcriptions.extend(adjusted_transcriptions)
                
                # Clean up chunk file
                os.remove(chunk_file)
                logger.info(f"Removed temporary chunk file: {chunk_file}")
            except Exception as e:
                logger.error(f"Error processing chunk {chunk_index} ({chunk_file}): {str(e)}")
                raise
        
        # Sort transcriptions by start time
        all_transcriptions.sort(key=lambda x: x[0])
        logger.info(f"Collected {len(all_transcriptions)} transcription segments for {wav_file}")
        
        # Generate SRT file with clean filename
        output_srt = os.path.join(OUTPUT_DIR, f"{file_stem}.srt")
        generate_srt(all_transcriptions, output_srt)
        
        # Clean up temp WAV file
        os.remove(wav_file)
        logger.info(f"Removed temporary WAV file: {wav_file}")
        
        logger.info(f"Completed processing for {wav_file}. Output: {output_srt}")

    logger.info("Transcription and SRT generation completed")

if __name__ == "__main__":
    logger.info("Executing Cell 3: Transcription and SRT Generation")
    transcribe_and_generate()
    logger.info("Cell 3 execution completed")


# How to Use This Subtitle Generator
# ==================================
#
# Step-by-Step Instructions:
#
# 1. Setting Up on Kaggle:
#    - Go to www.kaggle.com and create an account or sign in
#    - Confirm your account to enable internet access in the sandbox
#    - Create a new notebook
#    - In the notebook settings, enable GPU (Settings > Accelerator > GPU T4 x2)
#
# 2. Preparing Your Data:
#    - Create a dataset folder named "audioset"
#    - Upload your audio files (MP3 format) to this folder
#    - The files will be accessible at /kaggle/input/audioset/
#
# 3. Hugging Face Token (if required):
#    - Obtain a free token at huggingface.co/settings/tokens
#    - Uncomment and replace "your_huggingface_token_here" with your actual token
#    - This may be required depending on the model version being used
#
# 4. Configuring Language (IMPORTANT):
#    - This implementation is optimized for Spanish (language="es")
#    - To use with other languages, modify Cell 3:
#      a. Locate the transcribe_chunk function (around line 259)
#      b. Change language="es" to the appropriate language code
#      c. For example: language="en" for English, language="fr" for French
#      d. Refer to Whisper language codes for all supported languages
#
# 5. Running the Code:
#    - Copy and paste each of the three cells above into separate cells in your Kaggle notebook
#    - Run the cells in order (1, then 2, then 3)
#    - Wait for each cell to complete before running the next
#
# 6. Accessing Your Subtitles:
#    - After running all cells, your subtitle files (.srt) will be in:
#      /kaggle/working/subtitles/
#    - You can download these files directly from the Kaggle notebook interface
#
# 7. Improving Subtitle Quality:
#    - The generated subtitles will be in the same language as your audio
#    - To translate to English or another language:
#      a. Copy the text from the .srt files
#      b. Use a powerful AI model like Google Gemini 2.5 Pro
#      c. Provide context about your content for better translation
#      d. Let the AI process and improve the translation
#
# Technical Details:
# - Uses Faster-Whisper for speech recognition
# - Automatically converts MP3 to WAV with audio enhancement
# - Splits long audio files into 5-minute chunks for processing
# - Applies audio filters to improve transcription accuracy
# - Generates standard SRT subtitle files
#
# Troubleshooting:
# - If you encounter errors, check the log files in /kaggle/working/subtitles/
# - Ensure your audio files are in MP3 format
# - Make sure you have enabled GPU in your notebook settings
# - Verify that your Kaggle account is verified for internet access
#
# Performance Tips:
# - For best results, use clear audio with minimal background noise
# - The system works with audio content in multiple languages
# - This implementation is optimized for Spanish but works with other languages
# - Larger files will take longer to process but will be split automatically
# - Using GPU (T4 x2) significantly speeds up transcription