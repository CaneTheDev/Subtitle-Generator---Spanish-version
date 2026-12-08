package source

import (
	"fmt"
	"os"
	"regexp"
	"strings"
)

// SRTEntry represents a single subtitle entry
type SRTEntry struct {
	Index     string
	Timestamp string
	Text      string
}

// SRTReader handles reading and parsing SRT subtitle files
type SRTReader struct {
	timestampRegex *regexp.Regexp
}

// NewSRTReader creates a new SRT file reader
func NewSRTReader() *SRTReader {
	return &SRTReader{
		timestampRegex: regexp.MustCompile(`^\d{2}:\d{2}:\d{2},\d{3} --> \d{2}:\d{2}:\d{2},\d{3}$`),
	}
}

// Read reads and parses an SRT file
func (r *SRTReader) Read(filepath string) ([]SRTEntry, error) {
	content, err := os.ReadFile(filepath)
	if err != nil {
		return nil, fmt.Errorf("failed to read file: %w", err)
	}
	
	return r.Parse(string(content)), nil
}

// Parse parses SRT content into entries
func (r *SRTReader) Parse(content string) []SRTEntry {
	var entries []SRTEntry
	lines := strings.Split(content, "\n")

	var currentEntry SRTEntry
	var textLines []string
	state := "index" // states: index, timestamp, text

	for _, line := range lines {
		line = strings.TrimRight(line, "\r")

		// Empty line indicates end of entry
		if line == "" {
			if currentEntry.Index != "" {
				currentEntry.Text = strings.Join(textLines, "\n")
				entries = append(entries, currentEntry)
				currentEntry = SRTEntry{}
				textLines = []string{}
				state = "index"
			}
			continue
		}

		switch state {
		case "index":
			currentEntry.Index = line
			state = "timestamp"
		case "timestamp":
			if r.timestampRegex.MatchString(line) {
				currentEntry.Timestamp = line
				state = "text"
			} else {
				// Not a valid timestamp, might be malformed - treat as text
				textLines = append(textLines, line)
			}
		case "text":
			textLines = append(textLines, line)
		}
	}

	// Don't forget the last entry if file doesn't end with blank line
	if currentEntry.Index != "" {
		currentEntry.Text = strings.Join(textLines, "\n")
		entries = append(entries, currentEntry)
	}

	return entries
}

// SplitIntoChunks splits SRT entries into chunks by entry count
func (r *SRTReader) SplitIntoChunks(entries []SRTEntry, entriesPerChunk int) [][]SRTEntry {
	if len(entries) == 0 {
		return [][]SRTEntry{}
	}

	var chunks [][]SRTEntry
	
	for i := 0; i < len(entries); i += entriesPerChunk {
		end := i + entriesPerChunk
		if end > len(entries) {
			end = len(entries)
		}
		chunks = append(chunks, entries[i:end])
	}
	
	return chunks
}

// Rebuild reconstructs an SRT file from entries
func (r *SRTReader) Rebuild(entries []SRTEntry) string {
	var result strings.Builder
	
	for i, entry := range entries {
		result.WriteString(entry.Index)
		result.WriteString("\n")
		result.WriteString(entry.Timestamp)
		result.WriteString("\n")
		result.WriteString(entry.Text)
		result.WriteString("\n")
		
		// Add blank line between entries (except after last entry)
		if i < len(entries)-1 {
			result.WriteString("\n")
		}
	}
	
	return result.String()
}

// ExtractTextForTranslation extracts just the text from entries for translation
func (r *SRTReader) ExtractTextForTranslation(entries []SRTEntry) string {
	var texts []string
	for _, entry := range entries {
		if entry.Text != "" {
			texts = append(texts, entry.Text)
		}
	}
	return strings.Join(texts, "\n---\n")
}

// ReplaceTranslatedText replaces the text in entries with translated versions
func (r *SRTReader) ReplaceTranslatedText(entries []SRTEntry, translatedText string) []SRTEntry {
	// Split by the separator we used
	translatedParts := strings.Split(translatedText, "\n---\n")
	
	result := make([]SRTEntry, len(entries))
	copy(result, entries)
	
	textIndex := 0
	for i := range result {
		if result[i].Text != "" && textIndex < len(translatedParts) {
			result[i].Text = strings.TrimSpace(translatedParts[textIndex])
			textIndex++
		}
	}
	
	return result
}
