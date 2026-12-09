package readers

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

// SubtitleItem represents an ID-mapped entry for structured JSON translation
type SubtitleItem struct {
	ID   string `json:"id"`
	Text string `json:"text"`
}

// SRTReader handles reading and parsing SRT subtitle files
type SRTReader struct {
	timestampRegex *regexp.Regexp
}

// NewSRTReader creates a new SRT file reader
func NewSRTReader() *SRTReader {
	return &SRTReader{
		timestampRegex: regexp.MustCompile(`^\d{2}:\d{2}:\d{2},\d{3}\s*-->\s*\d{2}:\d{2}:\d{2},\d{3}`),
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
	content = strings.TrimPrefix(content, "\ufeff") // Strip UTF-8 BOM if present
	var entries []SRTEntry
	lines := strings.Split(content, "\n")

	var currentEntry SRTEntry
	var textLines []string
	state := "index"

	for _, line := range lines {
		line = strings.TrimRight(line, "\r")

		if strings.TrimSpace(line) == "" {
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
			currentEntry.Index = strings.TrimSpace(line)
			state = "timestamp"
		case "timestamp":
			if r.timestampRegex.MatchString(strings.TrimSpace(line)) {
				currentEntry.Timestamp = strings.TrimSpace(line)
				state = "text"
			} else {
				textLines = append(textLines, line)
			}
		case "text":
			textLines = append(textLines, line)
		}
	}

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

// ToSubtitleItems converts entries into ID-tagged items for JSON translation
func (r *SRTReader) ToSubtitleItems(entries []SRTEntry) []SubtitleItem {
	var items []SubtitleItem
	for _, entry := range entries {
		if strings.TrimSpace(entry.Text) != "" {
			items = append(items, SubtitleItem{
				ID:   entry.Index,
				Text: entry.Text,
			})
		}
	}
	return items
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

		if i < len(entries)-1 {
			result.WriteString("\n")
		}
	}

	return result.String()
}
