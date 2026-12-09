package translator

import (
	"encoding/json"
	"fmt"
	"log"
	"strings"

	"spanish-to-english/source/readers"
)

type SRTTranslator struct {
	client          *GeminiClient
	entriesPerChunk int
}

func NewSRTTranslator(client *GeminiClient, entriesPerChunk int) *SRTTranslator {
	return &SRTTranslator{
		client:          client,
		entriesPerChunk: entriesPerChunk,
	}
}

func (t *SRTTranslator) Translate(entries []readers.SRTEntry) ([]readers.SRTEntry, error) {
	log.Printf("Found %d subtitle entries", len(entries))

	if len(entries) == 0 {
		return entries, nil
	}

	reader := readers.NewSRTReader()
	chunks := reader.SplitIntoChunks(entries, t.entriesPerChunk)
	log.Printf("Split into %d JSON chunk(s) (%d entries/chunk)", len(chunks), t.entriesPerChunk)

	var translatedEntries []readers.SRTEntry

	for i, chunk := range chunks {
		label := fmt.Sprintf("%d/%d", i+1, len(chunks))
		log.Printf("Translating chunk %s (%d entries)...", label, len(chunk))

		items := reader.ToSubtitleItems(chunk)
		translatedMap, err := t.translateItemsWithVerification(items)
		if err != nil {
			return nil, fmt.Errorf("failed chunk %s: %w", label, err)
		}

		updated := make([]readers.SRTEntry, len(chunk))
		copy(updated, chunk)

		for idx := range updated {
			if tr, ok := translatedMap[updated[idx].Index]; ok && strings.TrimSpace(tr) != "" {
				updated[idx].Text = strings.TrimSpace(tr)
			}
		}

		translatedEntries = append(translatedEntries, updated...)
	}

	return translatedEntries, nil
}

func (t *SRTTranslator) translateItemsWithVerification(items []readers.SubtitleItem) (map[string]string, error) {
	resultMap := make(map[string]string)
	pending := items

	for pass := 1; pass <= 3 && len(pending) > 0; pass++ {
		if pass > 1 {
			log.Printf("  ↻ Retry pass %d for %d missed/untranslated line(s)...", pass, len(pending))
		}

		itemsJSON, err := json.Marshal(pending)
		if err != nil {
			return nil, err
		}

		prompt := fmt.Sprintf(`You are an expert Spanish-to-English TV subtitle translator.

Translate EVERY item in the JSON array below from Spanish into natural, idiomatic spoken English.

STRICT RULES:
1. Return a JSON array with the EXACT same "id" values for every single item.
2. Translate EVERY line completely into English—do NOT leave any line in Spanish.
3. Never merge or omit items. Adapt slang and idioms to natural English equivalents.

Input JSON:
%s`, string(itemsJSON))

		rawResp, err := t.client.SendWithRetry(prompt, true)
		if err != nil {
			return nil, err
		}

		rawResp = strings.TrimSpace(rawResp)
		rawResp = strings.TrimPrefix(rawResp, "```json")
		rawResp = strings.TrimPrefix(rawResp, "```")
		rawResp = strings.TrimSuffix(rawResp, "```")
		rawResp = strings.TrimSpace(rawResp)

		var outItems []readers.SubtitleItem
		if err := json.Unmarshal([]byte(rawResp), &outItems); err != nil {
			log.Printf("  ⚠ JSON parse failed on pass %d (%v); splitting batch...", pass, err)
			if len(pending) > 10 {
				mid := len(pending) / 2
				left, err := t.translateItemsWithVerification(pending[:mid])
				if err != nil {
					return nil, err
				}
				right, err := t.translateItemsWithVerification(pending[mid:])
				if err != nil {
					return nil, err
				}
				for k, v := range left {
					resultMap[k] = v
				}
				for k, v := range right {
					resultMap[k] = v
				}
				return resultMap, nil
			}
			continue
		}

		for _, item := range outItems {
			resultMap[item.ID] = item.Text
		}

		// Find any missing IDs or echoed Spanish lines
		var nextPending []readers.SubtitleItem
		for _, orig := range pending {
			tr, ok := resultMap[orig.ID]
			if !ok || looksUntranslated(orig.Text, tr) {
				nextPending = append(nextPending, orig)
			}
		}

		pending = nextPending
	}

	if len(pending) > 0 {
		log.Printf("  ⚠ %d short/ambiguous line(s) still matched original after 3 passes", len(pending))
	} else {
		log.Printf("  ✓ All %d entries verified translated & ID-aligned", len(items))
	}

	return resultMap, nil
}

// looksUntranslated catches entries where the model echoed Spanish back unchanged
func looksUntranslated(orig, translated string) bool {
	o := strings.TrimSpace(orig)
	t := strings.TrimSpace(translated)

	if t == "" {
		return true
	}

	if !strings.EqualFold(o, t) {
		return false
	}

	// Short universal words/names ("OK", "No", "Ah", "Iván") can legitimately match
	return len(strings.Fields(o)) >= 3 || strings.ContainsAny(o, "áéíóúüñÁÉÍÓÚÜÑ¿¡")
}
