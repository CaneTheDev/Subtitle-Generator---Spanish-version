package config

import (
	"log"
	"os"
	"strconv"
	"time"

	"github.com/joho/godotenv"
)

const (
	DefaultModel              = "gemini-3.5-flash-lite"
	DefaultFallbackModel      = "gemini-3.1-flash-lite"
	DefaultEntriesPerChunk    = 50
	DefaultSentencesPerChunk  = 100
	DefaultMaxRetries         = 4
	DefaultRetryDelaySeconds  = 15
	DefaultTimeoutSeconds     = 180
)

type Config struct {
	APIKeys           []string
	Model             string
	FallbackModel     string
	EntriesPerChunk   int
	SentencesPerChunk int
	MaxRetries        int
	RetryDelay        time.Duration
	Timeout           time.Duration
	InputDir          string
	OutputDir         string
}

func Load() (*Config, error) {
	if err := godotenv.Load(); err != nil {
		log.Println("No .env file found, using system environment variables")
	}

	apiKey1 := os.Getenv("GOOGLE_API_KEY")
	apiKey2 := os.Getenv("GOOGLE_API_KEY_2")

	if apiKey1 == "" {
		log.Fatal("Error: GOOGLE_API_KEY must be set in .env file")
	}

	apiKeys := []string{apiKey1}
	if apiKey2 != "" {
		apiKeys = append(apiKeys, apiKey2)
		log.Printf("Found %d API keys - will rotate on rate limits/503", len(apiKeys))
	} else {
		log.Println("Using single API key")
	}

	model := getEnvOrDefault("GEMINI_MODEL", DefaultModel)
	fallback := getEnvOrDefault("GEMINI_FALLBACK_MODEL", DefaultFallbackModel)
	
	log.Printf("Using model: %s (fallback: %s)", model, fallback)

	cfg := &Config{
		APIKeys:           apiKeys,
		Model:             model,
		FallbackModel:     fallback,
		EntriesPerChunk:   getEnvInt("ENTRIES_PER_CHUNK", DefaultEntriesPerChunk),
		SentencesPerChunk: getEnvInt("SENTENCES_PER_CHUNK", DefaultSentencesPerChunk),
		MaxRetries:        getEnvInt("MAX_RETRIES", DefaultMaxRetries),
		RetryDelay:        time.Duration(getEnvInt("RETRY_DELAY_SECONDS", DefaultRetryDelaySeconds)) * time.Second,
		Timeout:           time.Duration(getEnvInt("TIMEOUT_SECONDS", DefaultTimeoutSeconds)) * time.Second,
		InputDir:          getEnvOrDefault("INPUT_DIR", "./input"),
		OutputDir:         getEnvOrDefault("OUTPUT_DIR", "./output"),
	}

	log.Printf("Configuration: %d entries/chunk, %ds retry delay, %ds timeout",
		cfg.EntriesPerChunk, int(cfg.RetryDelay.Seconds()), int(cfg.Timeout.Seconds()))

	return cfg, nil
}

func getEnvOrDefault(key, defaultValue string) string {
	if val := os.Getenv(key); val != "" {
		return val
	}
	return defaultValue
}

func getEnvInt(key string, defaultValue int) int {
	if val := os.Getenv(key); val != "" {
		if intVal, err := strconv.Atoi(val); err == nil {
			return intVal
		}
	}
	return defaultValue
}
