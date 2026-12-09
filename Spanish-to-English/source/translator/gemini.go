package translator

import (
	"bytes"
	"encoding/json"
	"fmt"
	"io"
	"log"
	"net/http"
	"strings"
	"time"
)

const geminiAPIURL = "https://generativelanguage.googleapis.com/v1beta/models/%s:generateContent"

type GeminiClient struct {
	apiKeys       []string
	model         string
	fallbackModel string
	maxRetries    int
	retryDelay    time.Duration
	timeout       time.Duration
}

type geminiRequest struct {
	Contents         []content         `json:"contents"`
	GenerationConfig *generationConfig `json:"generationConfig,omitempty"`
}

type generationConfig struct {
	Temperature      *float64        `json:"temperature,omitempty"`
	ResponseMimeType string          `json:"responseMimeType,omitempty"`
	ResponseSchema   *responseSchema `json:"responseSchema,omitempty"`
	ThinkingConfig   *thinkingConfig `json:"thinkingConfig,omitempty"`
}

type responseSchema struct {
	Type  string        `json:"type"`
	Items *schemaObject `json:"items,omitempty"`
}

type schemaObject struct {
	Type       string                    `json:"type"`
	Properties map[string]schemaProperty `json:"properties"`
	Required   []string                  `json:"required"`
}

type schemaProperty struct {
	Type string `json:"type"`
}

type thinkingConfig struct {
	ThinkingLevel string `json:"thinkingLevel,omitempty"`
}

type content struct {
	Parts []part `json:"parts"`
}

type part struct {
	Text    string `json:"text"`
	Thought bool   `json:"thought,omitempty"`
}

type geminiResponse struct {
	Candidates []candidate `json:"candidates,omitempty"`
	Error      *struct {
		Message string `json:"message"`
		Code    int    `json:"code"`
	} `json:"error,omitempty"`
}

type candidate struct {
	Content      content `json:"content"`
	FinishReason string  `json:"finishReason,omitempty"`
}

func NewGeminiClient(apiKeys []string, model, fallbackModel string, maxRetries int, retryDelay, timeout time.Duration) *GeminiClient {
	return &GeminiClient{
		apiKeys:       apiKeys,
		model:         model,
		fallbackModel: fallbackModel,
		maxRetries:    maxRetries,
		retryDelay:    retryDelay,
		timeout:       timeout,
	}
}

func (c *GeminiClient) SendWithRetry(prompt string, expectJSON bool) (string, error) {
	currentKeyIndex := 0
	currentModel := c.model
	modelFallbackUsed := false
	var lastErr error

	for attempt := 0; attempt < c.maxRetries; attempt++ {
		if attempt > 0 {
			waitTime := c.retryDelay * time.Duration(attempt)
			log.Printf("  Retry attempt %d/%d after waiting %.1fs...", attempt, c.maxRetries-1, waitTime.Seconds())
			time.Sleep(waitTime)
		}

		apiKey := c.apiKeys[currentKeyIndex]
		keyLabel := fmt.Sprintf("key %d/%d", currentKeyIndex+1, len(c.apiKeys))

		startTime := time.Now()
		result, err := c.callAPI(apiKey, currentModel, prompt, expectJSON)
		elapsed := time.Since(startTime)

		if err == nil {
			log.Printf("  ✓ Success with %s using %s (%.1fs)", keyLabel, currentModel, elapsed.Seconds())
			return result, nil
		}

		lastErr = err
		log.Printf("  ✗ Failed with %s using %s (%.1fs): %v", keyLabel, currentModel, elapsed.Seconds(), err)

		isRateLimit := strings.Contains(err.Error(), "429") || strings.Contains(err.Error(), "RESOURCE_EXHAUSTED")
		isUnavailable := strings.Contains(err.Error(), "503") || strings.Contains(err.Error(), "UNAVAILABLE")

		// Rotate key on BOTH 429 and 503
		if (isRateLimit || isUnavailable) && len(c.apiKeys) > 1 {
			currentKeyIndex = (currentKeyIndex + 1) % len(c.apiKeys)
			log.Printf("  → Rotating to key %d/%d", currentKeyIndex+1, len(c.apiKeys))
		}

		if isUnavailable && !modelFallbackUsed && currentModel != c.fallbackModel {
			currentModel = c.fallbackModel
			modelFallbackUsed = true
			log.Printf("  → Switching to fallback model: %s", c.fallbackModel)
		}
	}

	return "", lastErr
}

func (c *GeminiClient) callAPI(apiKey, model, prompt string, expectJSON bool) (string, error) {
	temp := 0.2
	genCfg := &generationConfig{
		Temperature: &temp,
	}

	if expectJSON {
		genCfg.ResponseMimeType = "application/json"
		genCfg.ResponseSchema = &responseSchema{
			Type: "ARRAY",
			Items: &schemaObject{
				Type: "OBJECT",
				Properties: map[string]schemaProperty{
					"id":   {Type: "STRING"},
					"text": {Type: "STRING"},
				},
				Required: []string{"id", "text"},
			},
		}
	}

	// Only apply thinkingLevel to non-Lite Gemini 3/4 models
	if (strings.Contains(model, "gemini-4") || strings.Contains(model, "gemini-3")) && !strings.Contains(model, "lite") {
		genCfg.ThinkingConfig = &thinkingConfig{ThinkingLevel: "LOW"}
	}

	reqBody := geminiRequest{
		Contents:         []content{{Parts: []part{{Text: prompt}}}},
		GenerationConfig: genCfg,
	}

	jsonData, err := json.Marshal(reqBody)
	if err != nil {
		return "", err
	}

	url := fmt.Sprintf(geminiAPIURL, model) + "?key=" + apiKey
	req, err := http.NewRequest("POST", url, bytes.NewBuffer(jsonData))
	if err != nil {
		return "", err
	}

	req.Header.Set("Content-Type", "application/json")

	client := &http.Client{Timeout: c.timeout}
	resp, err := client.Do(req)
	if err != nil {
		return "", err
	}
	defer resp.Body.Close()

	body, err := io.ReadAll(resp.Body)
	if err != nil {
		return "", err
	}

	if resp.StatusCode != http.StatusOK {
		return "", fmt.Errorf("API returned status %d: %s", resp.StatusCode, string(body))
	}

	var geminiResp geminiResponse
	if err := json.Unmarshal(body, &geminiResp); err != nil {
		return "", fmt.Errorf("failed to parse response: %w", err)
	}

	if geminiResp.Error != nil {
		return "", fmt.Errorf("API error (%d): %s", geminiResp.Error.Code, geminiResp.Error.Message)
	}

	if len(geminiResp.Candidates) == 0 || len(geminiResp.Candidates[0].Content.Parts) == 0 {
		return "", fmt.Errorf("empty response from API")
	}

	cand := geminiResp.Candidates[0]
	if cand.FinishReason == "MAX_TOKENS" {
		log.Printf("  ⚠ Response hit MAX_TOKENS; JSON repair/retry will catch remaining lines")
	}

	var out strings.Builder
	for _, p := range cand.Content.Parts {
		if !p.Thought {
			out.WriteString(p.Text)
		}
	}

	return strings.TrimSpace(out.String()), nil
}
