package translator

import (
	"fmt"
	"log"
	"strings"

	"spanish-to-english/source/readers"
)

type TXTTranslator struct {
	client            *GeminiClient
	sentencesPerChunk int
}

func NewTXTTranslator(client *GeminiClient, sentencesPerChunk int) *TXTTranslator {
	return &TXTTranslator{
		client:            client,
		sentencesPerChunk: sentencesPerChunk,
	}
}

func (t *TXTTranslator) Translate(content string) (string, error) {
	if content == "" {
		return "", nil
	}

	reader := readers.NewTXTReader()
	chunks := reader.SplitIntoChunks(content, t.sentencesPerChunk)
	log.Printf("Split into %d chunk(s)", len(chunks))

	var translatedChunks []string

	for i, chunk := range chunks {
		log.Printf("Translating TXT chunk %d/%d...", i+1, len(chunks))

		prompt := "Translate this Spanish TV script text into natural, fluent English. Return ONLY the translated text:\n\n" + chunk
		translatedText, err := t.client.SendWithRetry(prompt, false)
		if err != nil {
			return "", fmt.Errorf("failed chunk %d: %w", i+1, err)
		}

		translatedChunks = append(translatedChunks, translatedText)
	}

	return strings.Join(translatedChunks, "\n"), nil
}
