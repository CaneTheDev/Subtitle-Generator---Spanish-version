# Multilingual Audio to Subtitle Generator

This project provides a complete solution for converting audio files in multiple languages to subtitle files (.srt format) using advanced speech recognition technology. While optimized for Spanish in this implementation, it can be easily adapted for other languages. The system is designed to run on Kaggle's platform to leverage GPU acceleration for faster processing.

## Features

- Converts audio files in multiple languages to professional subtitle files (.srt)
- Uses Faster-Whisper for high-accuracy speech recognition across languages
- Automatically processes and enhances audio quality
- Splits large audio files into manageable chunks for processing
- Generates standard-compliant subtitle files ready for use
- Easily configurable for different languages

## How It Works

The subtitle generation process is divided into three main steps:

1. **Dependency Installation**: Installs all required libraries including Faster-Whisper, librosa, and FFmpeg
2. **Audio Processing**: Converts MP3 files to WAV format with audio enhancement and splits them into chunks
3. **Transcription & Subtitle Generation**: Uses the Whisper model to transcribe Spanish audio and generate SRT subtitle files

## Requirements

- Kaggle account (free)
- Audio files in MP3 format
- Internet access (requires verified Kaggle account)

## Setup Instructions

1. Create a Kaggle account at [kaggle.com](https://www.kaggle.com)
2. Verify your account to enable internet access in notebooks
3. Create a new Kaggle notebook
4. In notebook settings, enable GPU (Settings > Accelerator > GPU T4 x2)
5. Create a dataset folder named "audioset"
6. Upload your MP3 audio files to the "audioset" folder
7. Obtain a free Hugging Face token at [huggingface.co/settings/tokens](https://huggingface.co/settings/tokens) if required by the model
8. Copy the code from `how_to_use_subtitle_generator.py` into three separate cells
9. Uncomment and update the HF_TOKEN variable with your own token if needed
10. Run the cells in sequence

## Usage

1. Place your Spanish MP3 audio files in the `/kaggle/input/audioset/` directory
2. Execute the three cells in order
3. Find your generated subtitle files in `/kaggle/working/subtitles/`
4. Download the .srt files from the Kaggle interface

## Language Configuration

This implementation is optimized for Spanish audio content (language code "es"). To use with other languages:

1. In Cell 3, locate the `transcribe_chunk` function
2. Change `language="es"` to the appropriate language code (e.g., "en" for English, "fr" for French)
3. Refer to the [Whisper language codes](https://github.com/openai/whisper/blob/main/whisper/tokenizer.py) for supported languages

## Improving Results

The generated subtitles will be in the same language as your audio. To translate to English or other languages:
1. Copy the text from the .srt files
2. Use an advanced AI model like Google Gemini 2.5 Pro
3. Provide context about your content for better translation
4. Let the AI process and improve the translation

## Acknowledgements

Special thanks to [Kaggle](https://www.kaggle.com) for providing free access to powerful computing resources including GPUs. Their platform makes it possible for developers and researchers to experiment with machine learning models that would otherwise require expensive hardware.

## Creator

Created by DevCane

For questions or support, please refer to the documentation in `how_to_use_subtitle_generator.py`.