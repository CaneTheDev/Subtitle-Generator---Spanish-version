package readers

import (
	"fmt"
	"os"
	"strings"
)

// TXTReader handles reading plain text subtitle files
type TXTReader struct{}

// NewTXTReader creates a new TXT file reader
func NewTXTReader() *TXTReader {
	return &TXTReader{}
}

// Read reads a TXT file and returns its content
func (r *TXTReader) Read(filepath string) (string, error) {
	content, err := os.ReadFile(filepath)
	if err != nil {
		return "", fmt.Errorf("failed to read file: %w", err)
	}
	return string(content), nil
}

// SplitIntoChunks splits text content into chunks by sentence count
func (r *TXTReader) SplitIntoChunks(content string, sentencesPerChunk int) []string {
	if content == "" {
		return []string{}
	}

	// Split by common sentence endings
	sentences := splitIntoSentences(content)
	
	var chunks []string
	var currentChunk []string

	for _, sentence := range sentences {
		currentChunk = append(currentChunk, sentence)
		
		if len(currentChunk) >= sentencesPerChunk {
			chunks = append(chunks, strings.Join(currentChunk, ""))
			currentChunk = []string{}
		}
	}

	// Add remaining sentences
	if len(currentChunk) > 0 {
		chunks = append(chunks, strings.Join(currentChunk, ""))
	}

	return chunks
}

// splitIntoSentences splits text into sentences while preserving structure
func splitIntoSentences(text string) []string {
	var sentences []string
	var current strings.Builder
	
	lines := strings.Split(text, "\n")
	
	for _, line := range lines {
		if line == "" {
			// Preserve empty lines
			if current.Len() > 0 {
				sentences = append(sentences, current.String())
				current.Reset()
			}
			sentences = append(sentences, "\n")
			continue
		}
		
		current.WriteString(line)
		current.WriteString("\n")
		
		// Check if line ends with sentence terminators
		trimmed := strings.TrimSpace(line)
		if strings.HasSuffix(trimmed, ".") || 
		   strings.HasSuffix(trimmed, "!") || 
		   strings.HasSuffix(trimmed, "?") ||
		   strings.HasSuffix(trimmed, "...") {
			sentences = append(sentences, current.String())
			current.Reset()
		}
	}
	
	// Add any remaining text
	if current.Len() > 0 {
		sentences = append(sentences, current.String())
	}
	
	return sentences
}
