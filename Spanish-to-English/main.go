package main

import (
	"fmt"
	"log"
	"os"
	"path/filepath"
	"strings"

	"spanish-to-english/source/config"
	"spanish-to-english/source/readers"
	"spanish-to-english/source/translator"
)

func main() {
	cfg, err := config.Load()
	if err != nil {
		log.Fatalf("Failed to load configuration: %v", err)
	}

	// Ensure directories exist
	_ = os.MkdirAll(cfg.InputDir, 0755)
	_ = os.MkdirAll(cfg.OutputDir, 0755)

	// Find all text and SRT files
	txtFiles, _ := filepath.Glob(filepath.Join(cfg.InputDir, "*.txt"))
	srtFiles, _ := filepath.Glob(filepath.Join(cfg.InputDir, "*.srt"))
	files := append(txtFiles, srtFiles...)

	if len(files) == 0 {
		log.Println("No .txt or .srt files found in input directory")
		return
	}

	log.Printf("Found %d file(s) to translate\n", len(files))

	// Create Gemini client
	geminiClient := translator.NewGeminiClient(
		cfg.APIKeys,
		cfg.Model,
		cfg.FallbackModel,
		cfg.MaxRetries,
		cfg.RetryDelay,
		cfg.Timeout,
	)

	// Create translators
	srtTranslator := translator.NewSRTTranslator(geminiClient, cfg.EntriesPerChunk)
	txtTranslator := translator.NewTXTTranslator(geminiClient, cfg.SentencesPerChunk)

	// Process each file
	for _, file := range files {
		if err := processFile(file, cfg, srtTranslator, txtTranslator); err != nil {
			log.Printf("Error processing %s: %v", filepath.Base(file), err)
		}
	}

	log.Println("Translation complete!")
}

func processFile(inputPath string, cfg *config.Config, srtTrans *translator.SRTTranslator, txtTrans *translator.TXTTranslator) error {
	filename := filepath.Base(inputPath)
	log.Printf("Processing: %s", filename)

	isSRT := strings.HasSuffix(strings.ToLower(filename), ".srt")

	var translatedContent string
	var err error

	if isSRT {
		translatedContent, err = processSRTFile(inputPath, srtTrans)
	} else {
		translatedContent, err = processTXTFile(inputPath, txtTrans)
	}

	if err != nil {
		return err
	}

	// Write output file with "_en" suffix before extension
	ext := filepath.Ext(inputPath)
	nameWithoutExt := strings.TrimSuffix(filename, ext)
	outputFilename := nameWithoutExt + "_en" + ext
	outputPath := filepath.Join(cfg.OutputDir, outputFilename)

	if err := os.WriteFile(outputPath, []byte(translatedContent), 0644); err != nil {
		return fmt.Errorf("failed to write output file: %w", err)
	}

	log.Printf("✓ Translated: %s -> %s", filename, outputFilename)
	return nil
}

func processSRTFile(filepath string, translator *translator.SRTTranslator) (string, error) {
	reader := readers.NewSRTReader()

	entries, err := reader.Read(filepath)
	if err != nil {
		return "", err
	}

	translatedEntries, err := translator.Translate(entries)
	if err != nil {
		return "", err
	}

	return reader.Rebuild(translatedEntries), nil
}

func processTXTFile(filepath string, translator *translator.TXTTranslator) (string, error) {
	reader := readers.NewTXTReader()

	content, err := reader.Read(filepath)
	if err != nil {
		return "", err
	}

	return translator.Translate(content)
}
