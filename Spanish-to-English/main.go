package main

import (
	"bytes"
	"encoding/json"
	"fmt"
	"io"
	"log"
	"net/http"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"time"

	"spanish-to-english/source"

	"github.com/joho/godotenv"
)

const (
	inputDir           = "./input"
	outputDir          = "./output"
	defaultModel       = "gemini-3.5-flash-lite" // Best for high volume: 15 RPM, 250K TPM, ~200 episodes/day
	fallbackModel      = "gemini-3.1-flash-lite" // High-volume fallback: 15 RPM, 250K TPM, ~200 episodes/day
	geminiAPIURL       = "https://generativelanguage.googleapis.com/v1beta/models/%s:generateContent"
	
	// Default chunk sizes (can be overridden by environment variables)
	defaultEntriesPerChunk   = 80  // Sweet spot: ~5 requests/episode, high alignment accuracy
	defaultSentencesPerChunk = 100 // For TXT: increased for better context
	defaultMaxRetries        = 3
	defaultRetryDelay        = 15 * time.Second // Wait for rate limit window to clear
	defaultTimeout           = 180 * time.Second // Longer timeout for large chunks
)

type TranslationConfig struct {
	EntriesPerChunk   int
	SentencesPerChunk int
	MaxRetries        int
	RetryDelay        time.Duration
	Timeout           time.Duration
}

type GeminiRequest struct {
	Contents         []Content         `json:"contents"`
	GenerationConfig *GenerationConfig `json:"generationConfig,omitempty"`
}

type GenerationConfig struct {
	ThinkingConfig *ThinkingConfig `json:"thinkingConfig,omitempty"`
}

type ThinkingConfig struct {
	ThinkingLevel string `json:"thinkingLevel,omitempty"` // "LOW", "MEDIUM", "HIGH"
}

type Content struct {
	Parts []Part `json:"parts"`
}

type Part struct {
	Text string `json:"text"`
}

type GeminiResponse struct {
	Candidates []Candidate `json:"candidates,omitempty"`
	Error      *struct {
		Message string `json:"message"`
		Code    int    `json:"code"`
	} `json:"error,omitempty"`
}

type Candidate struct {
	Content Content `json:"content"`
}

func main() {
	// Load environment variables
	if err := godotenv.Load(); err != nil {
		log.Println("No .env file found, using system environment variables")
	}

	// Get API keys (support multiple keys for rate limiting)
	apiKey1 := os.Getenv("GOOGLE_API_KEY")
	apiKey2 := os.Getenv("GOOGLE_API_KEY_2")
	
	if apiKey1 == "" {
		log.Fatal("Error: GOOGLE_API_KEY must be set in .env file")
	}
	
	var apiKeys []string
	apiKeys = append(apiKeys, apiKey1)
	if apiKey2 != "" {
		apiKeys = append(apiKeys, apiKey2)
		log.Printf("Found %d API keys - will rotate on rate limits", len(apiKeys))
		log.Println("Note: Keys must be from different Google Cloud projects to get separate quotas")
	} else {
		log.Println("Using single API key")
	}

	// Get model from env or use default
	model := os.Getenv("GEMINI_MODEL")
	if model == "" {
		model = defaultModel
	}
	log.Printf("Using model: %s", model)
	
	// Get fallback model from env or use default
	fallback := os.Getenv("GEMINI_FALLBACK_MODEL")
	if fallback == "" {
		fallback = fallbackModel
	}
	if fallback != model {
		log.Printf("Fallback model: %s (auto-switches if primary unavailable)", fallback)
	}

	// Get configurable chunk sizes from env or use defaults
	entriesPerChunk := getEnvInt("ENTRIES_PER_CHUNK", defaultEntriesPerChunk)
	sentencesPerChunk := getEnvInt("SENTENCES_PER_CHUNK", defaultSentencesPerChunk)
	maxRetries := getEnvInt("MAX_RETRIES", defaultMaxRetries)
	retryDelaySec := getEnvInt("RETRY_DELAY_SECONDS", int(defaultRetryDelay.Seconds()))
	timeoutSec := getEnvInt("TIMEOUT_SECONDS", int(defaultTimeout.Seconds()))
	
	config := TranslationConfig{
		EntriesPerChunk:   entriesPerChunk,
		SentencesPerChunk: sentencesPerChunk,
		MaxRetries:        maxRetries,
		RetryDelay:        time.Duration(retryDelaySec) * time.Second,
		Timeout:           time.Duration(timeoutSec) * time.Second,
	}
	
	log.Printf("Configuration: %d entries/chunk, %d sentences/chunk, %ds retry delay, %ds timeout",
		config.EntriesPerChunk, config.SentencesPerChunk, retryDelaySec, timeoutSec)

	// Ensure directories exist
	if err := os.MkdirAll(inputDir, 0755); err != nil {
		log.Fatalf("Failed to create input directory: %v", err)
	}
	if err := os.MkdirAll(outputDir, 0755); err != nil {
		log.Fatalf("Failed to create output directory: %v", err)
	}

	// Find all text and SRT files
	txtFiles, _ := filepath.Glob(filepath.Join(inputDir, "*.txt"))
	srtFiles, _ := filepath.Glob(filepath.Join(inputDir, "*.srt"))
	files := append(txtFiles, srtFiles...)

	if len(files) == 0 {
		log.Println("No .txt or .srt files found in input directory")
		return
	}

	log.Printf("Found %d file(s) to translate\n", len(files))

	for _, file := range files {
		if err := processFile(apiKeys, model, file, config); err != nil {
			log.Printf("Error processing %s: %v", filepath.Base(file), err)
			continue
		}
	}

	log.Println("Translation complete!")
}

func getEnvInt(key string, defaultValue int) int {
	if val := os.Getenv(key); val != "" {
		if intVal, err := strconv.Atoi(val); err == nil {
			return intVal
		}
	}
	return defaultValue
}

func processFile(apiKeys []string, model, inputPath string, config TranslationConfig) error {
	filename := filepath.Base(inputPath)
	log.Printf("Processing: %s", filename)

	isSRT := strings.HasSuffix(strings.ToLower(filename), ".srt")

	var translatedContent string
	var err error

	if isSRT {
		translatedContent, err = processSRTFile(apiKeys, model, inputPath, config)
	} else {
		translatedContent, err = processTXTFile(apiKeys, model, inputPath, config)
	}

	if err != nil {
		return err
	}

	// Write output file with "_en" suffix before extension
	ext := filepath.Ext(inputPath)
	nameWithoutExt := strings.TrimSuffix(filepath.Base(inputPath), ext)
	outputFilename := nameWithoutExt + "_en" + ext
	outputPath := filepath.Join(outputDir, outputFilename)
	
	if err := os.WriteFile(outputPath, []byte(translatedContent), 0644); err != nil {
		return fmt.Errorf("failed to write output file: %w", err)
	}

	log.Printf("✓ Translated: %s -> %s", filename, outputFilename)
	return nil
}

func processSRTFile(apiKeys []string, model, filepath string, config TranslationConfig) (string, error) {
	reader := source.NewSRTReader()

	entries, err := reader.Read(filepath)
	if err != nil {
		return "", err
	}

	log.Printf("Found %d subtitle entries", len(entries))

	if len(entries) == 0 {
		return "", nil
	}

	chunks := reader.SplitIntoChunks(entries, config.EntriesPerChunk)
	log.Printf("Split into %d chunk(s) (%d entries per chunk)", len(chunks), config.EntriesPerChunk)

	// Recursive helper: verifies "---" count matches input; splits in half if misaligned
	var translateChunkSafe func(chunk []source.SRTEntry, label string) ([]source.SRTEntry, error)
	translateChunkSafe = func(chunk []source.SRTEntry, label string) ([]source.SRTEntry, error) {
		textToTranslate := reader.ExtractTextForTranslation(chunk)
		expectedSeps := strings.Count(textToTranslate, "\n---\n")

		translatedText, err := translateWithGemini(apiKeys, model, textToTranslate, true, config)
		if err != nil {
			return nil, err
		}

		// Strip accidental markdown fences if any
		translatedText = strings.TrimSpace(translatedText)
		translatedText = strings.TrimPrefix(translatedText, "```")
		translatedText = strings.TrimSuffix(translatedText, "```")
		translatedText = strings.TrimSpace(translatedText)

		actualSeps := strings.Count(translatedText, "\n---\n")

		if actualSeps != expectedSeps {
			log.Printf("  ⚠ Chunk %s mismatch: expected %d separators, got %d", label, expectedSeps, actualSeps)

			// Split in half and retry if chunk has more than 10 entries
			if len(chunk) > 10 {
				mid := len(chunk) / 2
				log.Printf("  → Auto-splitting chunk %s (%d entries) into %d + %d...", label, len(chunk), mid, len(chunk)-mid)

				left, err := translateChunkSafe(chunk[:mid], label+"a")
				if err != nil {
					return nil, err
				}

				right, err := translateChunkSafe(chunk[mid:], label+"b")
				if err != nil {
					return nil, err
				}

				return append(left, right...), nil
			}

			log.Printf("  ⚠ Small chunk %s still mismatched; applying best-effort replacement", label)
		} else {
			log.Printf("  ✓ Chunk %s separator count verified (%d separators)", label, actualSeps)
		}

		return reader.ReplaceTranslatedText(chunk, translatedText), nil
	}

	var translatedEntries []source.SRTEntry

	for i, chunk := range chunks {
		label := fmt.Sprintf("%d/%d", i+1, len(chunks))
		log.Printf("Translating chunk %s (%d entries)...", label, len(chunk))

		translatedChunk, err := translateChunkSafe(chunk, label)
		if err != nil {
			return "", fmt.Errorf("failed to translate chunk %s: %w", label, err)
		}

		translatedEntries = append(translatedEntries, translatedChunk...)
	}

	return reader.Rebuild(translatedEntries), nil
}

func processTXTFile(apiKeys []string, model, filepath string, config TranslationConfig) (string, error) {
	reader := source.NewTXTReader()

	content, err := reader.Read(filepath)
	if err != nil {
		return "", err
	}

	if content == "" {
		return "", nil
	}

	chunks := reader.SplitIntoChunks(content, config.SentencesPerChunk)
	log.Printf("Split into %d chunk(s) (%d sentences per chunk)", len(chunks), config.SentencesPerChunk)

	var translatedChunks []string

	for i, chunk := range chunks {
		log.Printf("Translating chunk %d/%d...", i+1, len(chunks))

		translatedText, err := translateWithGemini(apiKeys, model, chunk, false, config)
		if err != nil {
			return "", fmt.Errorf("failed to translate chunk %d: %w", i+1, err)
		}

		translatedChunks = append(translatedChunks, translatedText)
	}

	return strings.Join(translatedChunks, ""), nil
}

func translateWithGemini(apiKeys []string, model, text string, isSRT bool, config TranslationConfig) (string, error) {
	var prompt string

	if isSRT {
		prompt = `You are a professional subtitle translator specializing in Spanish to English translation for movies and TV shows.

Your task:
1. Translate the Spanish subtitles to natural, fluent English
2. Maintain the tone, emotion, and cultural context appropriate for film/TV dialogue
3. Keep informal speech informal, formal speech formal
4. CRITICAL: Keep the EXACT same number of subtitle blocks separated by "---". NEVER merge two blocks into one or drop a "---" separator, even for 1-word replies like "¿Qué?" or "Sí."
5. Do not add explanations or extra text - only return the translated subtitles in the exact same structure
6. Do not wrap the output in markdown code blocks

The subtitles are from a movie/show, so use natural conversational English that sounds authentic for the medium.

Spanish subtitles to translate:

` + text
	} else {
		prompt = `You are a professional translator specializing in Spanish to English translation for movie and TV show scripts.

Your task:
1. Translate the Spanish text to natural, fluent English
2. Maintain the tone, emotion, and cultural context appropriate for film/TV dialogue
3. Keep informal speech informal, formal speech formal
4. Preserve line breaks and formatting exactly as given
5. Do not add explanations or extra text - only return the translated text

The text is from a movie/show, so use natural conversational English that sounds authentic for the medium.

Spanish text to translate:

` + text
	}

	currentKeyIndex := 0
	currentModel := model
	modelFallbackUsed := false
	var lastErr error
	
	for attempt := 0; attempt < config.MaxRetries; attempt++ {
		if attempt > 0 {
			waitTime := config.RetryDelay * time.Duration(attempt)
			log.Printf("  Retry attempt %d/%d after waiting %.1fs...", attempt, config.MaxRetries-1, waitTime.Seconds())
			time.Sleep(waitTime)
		}

		// Use current API key
		apiKey := apiKeys[currentKeyIndex]
		keyLabel := fmt.Sprintf("key %d/%d", currentKeyIndex+1, len(apiKeys))
		
		startTime := time.Now()
		result, err := callGeminiAPI(apiKey, currentModel, prompt, config.Timeout)
		elapsed := time.Since(startTime)
		
		if err == nil {
			if attempt > 0 || modelFallbackUsed || elapsed > 5*time.Second {
				modelLabel := currentModel
				if modelFallbackUsed {
					modelLabel += " (fallback)"
				}
				log.Printf("  ✓ Success with %s using %s (took %.1fs)", keyLabel, modelLabel, elapsed.Seconds())
			}
			return result, nil
		}

		lastErr = err
		log.Printf("  ✗ Failed with %s using %s after %.1fs: %v", keyLabel, currentModel, elapsed.Seconds(), err)
		
		// Check if it's a rate limit error
		isRateLimit := strings.Contains(err.Error(), "429") || 
					  strings.Contains(err.Error(), "rate") ||
					  strings.Contains(err.Error(), "quota") ||
					  strings.Contains(err.Error(), "RESOURCE_EXHAUSTED")
		
		// Check if model is unavailable (high demand, 503)
		isUnavailable := strings.Contains(err.Error(), "high demand") || 
						 strings.Contains(err.Error(), "503") || 
						 strings.Contains(err.Error(), "UNAVAILABLE")
		
		// If we have multiple keys and hit rate limit, switch to next key
		if isRateLimit && len(apiKeys) > 1 {
			currentKeyIndex = (currentKeyIndex + 1) % len(apiKeys)
			log.Printf("  → Switching to %s due to rate limit", fmt.Sprintf("key %d/%d", currentKeyIndex+1, len(apiKeys)))
			continue
		}
		
		// If model is unavailable and we haven't tried fallback yet, switch to fallback model
		if isUnavailable && !modelFallbackUsed && currentModel != fallbackModel {
			currentModel = fallbackModel
			modelFallbackUsed = true
			log.Printf("  → Switching to fallback model: %s (more stable)", fallbackModel)
			attempt-- // Don't count this as a retry attempt since we're trying different model
			continue
		}
		
		// For unavailable errors, continue retrying
		if isUnavailable {
			continue
		}
		
		// For other errors, don't retry
		break
	}

	return "", lastErr
}

func callGeminiAPI(apiKey, model, prompt string, timeout time.Duration) (string, error) {
	reqBody := GeminiRequest{
		Contents: []Content{
			{
				Parts: []Part{
					{Text: prompt},
				},
			},
		},
	}

	// For Gemini 4 models (gemini-4-*), use LOW thinking level for faster translation
	// Gemini 4 models default to HIGH thinking which adds extra reasoning time
	if strings.Contains(model, "gemini-4") || strings.Contains(model, "gemini-3") {
		reqBody.GenerationConfig = &GenerationConfig{
			ThinkingConfig: &ThinkingConfig{
				ThinkingLevel: "LOW", // Maximum speed while keeping quality
			},
		}
	}

	jsonData, err := json.Marshal(reqBody)
	if err != nil {
		return "", fmt.Errorf("failed to marshal request: %w", err)
	}

	url := fmt.Sprintf(geminiAPIURL, model) + "?key=" + apiKey
	req, err := http.NewRequest("POST", url, bytes.NewBuffer(jsonData))
	if err != nil {
		return "", fmt.Errorf("failed to create request: %w", err)
	}

	req.Header.Set("Content-Type", "application/json")

	client := &http.Client{Timeout: timeout}
	resp, err := client.Do(req)
	if err != nil {
		return "", fmt.Errorf("API request failed: %w", err)
	}
	defer resp.Body.Close()

	body, err := io.ReadAll(resp.Body)
	if err != nil {
		return "", fmt.Errorf("failed to read response: %w", err)
	}

	if resp.StatusCode != http.StatusOK {
		return "", fmt.Errorf("API returned status %d: %s", resp.StatusCode, string(body))
	}

	var geminiResp GeminiResponse
	if err := json.Unmarshal(body, &geminiResp); err != nil {
		return "", fmt.Errorf("failed to parse response: %w\nResponse: %s", err, string(body))
	}

	if geminiResp.Error != nil {
		return "", fmt.Errorf("API error (%d): %s", geminiResp.Error.Code, geminiResp.Error.Message)
	}

	if len(geminiResp.Candidates) == 0 || len(geminiResp.Candidates[0].Content.Parts) == 0 {
		return "", fmt.Errorf("empty response from API")
	}

	return strings.TrimSpace(geminiResp.Candidates[0].Content.Parts[0].Text), nil
}


