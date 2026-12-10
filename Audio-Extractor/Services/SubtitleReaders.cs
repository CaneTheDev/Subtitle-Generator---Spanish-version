using System.Text;
using System.Text.RegularExpressions;
using AudioExtractor.Models;

namespace AudioExtractor.Services;

public sealed class SrtReader
{
    private static readonly Regex TimestampRegex = new(
        @"^\d{2}:\d{2}:\d{2},\d{3}\s*-->\s*\d{2}:\d{2}:\d{2},\d{3}",
        RegexOptions.Compiled);

    public List<SrtEntry> Parse(string content)
    {
        if (content.StartsWith('\ufeff'))
        {
            content = content[1..];
        }

        var entries = new List<SrtEntry>();
        var lines = content.Split('\n');

        var currentEntry = new SrtEntry();
        var textLines = new List<string>();
        var state = "index";

        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd('\r');

            if (string.IsNullOrWhiteSpace(line))
            {
                if (!string.IsNullOrEmpty(currentEntry.Index))
                {
                    currentEntry.Text = string.Join("\n", textLines);
                    entries.Add(currentEntry);
                    currentEntry = new SrtEntry();
                    textLines.Clear();
                    state = "index";
                }
                continue;
            }

            switch (state)
            {
                case "index":
                    currentEntry.Index = line.Trim();
                    state = "timestamp";
                    break;
                case "timestamp":
                    if (TimestampRegex.IsMatch(line.Trim()))
                    {
                        currentEntry.Timestamp = line.Trim();
                        state = "text";
                    }
                    else
                    {
                        textLines.Add(line);
                    }
                    break;
                case "text":
                    textLines.Add(line);
                    break;
            }
        }

        if (!string.IsNullOrEmpty(currentEntry.Index))
        {
            currentEntry.Text = string.Join("\n", textLines);
            entries.Add(currentEntry);
        }

        return entries;
    }

    public List<List<SrtEntry>> SplitIntoChunks(List<SrtEntry> entries, int entriesPerChunk)
    {
        var chunks = new List<List<SrtEntry>>();
        if (entries.Count == 0) return chunks;

        int chunkSize = Math.Max(1, entriesPerChunk);
        for (int i = 0; i < entries.Count; i += chunkSize)
        {
            int count = Math.Min(chunkSize, entries.Count - i);
            chunks.Add(entries.GetRange(i, count));
        }

        return chunks;
    }

    public List<SubtitleItem> ToSubtitleItems(List<SrtEntry> entries)
    {
        var items = new List<SubtitleItem>();
        foreach (var entry in entries)
        {
            if (!string.IsNullOrWhiteSpace(entry.Text))
            {
                items.Add(new SubtitleItem
                {
                    Id = entry.Index,
                    Text = entry.Text
                });
            }
        }
        return items;
    }

    public string Rebuild(List<SrtEntry> entries)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            sb.Append(entry.Index).Append('\n');
            sb.Append(entry.Timestamp).Append('\n');
            sb.Append(entry.Text).Append('\n');

            if (i < entries.Count - 1)
            {
                sb.Append('\n');
            }
        }
        return sb.ToString();
    }
}

public sealed class TxtReader
{
    public List<string> SplitIntoChunks(string content, int sentencesPerChunk)
    {
        if (string.IsNullOrEmpty(content))
        {
            return new List<string>();
        }

        var sentences = SplitIntoSentences(content);
        var chunks = new List<string>();
        var currentChunk = new List<string>();
        int limit = Math.Max(1, sentencesPerChunk);

        foreach (var sentence in sentences)
        {
            currentChunk.Add(sentence);
            if (currentChunk.Count >= limit)
            {
                chunks.Add(string.Concat(currentChunk));
                currentChunk.Clear();
            }
        }

        if (currentChunk.Count > 0)
        {
            chunks.Add(string.Concat(currentChunk));
        }

        return chunks;
    }

    private static List<string> SplitIntoSentences(string text)
    {
        var sentences = new List<string>();
        var current = new StringBuilder();
        var lines = text.Split('\n');

        foreach (var line in lines)
        {
            if (line == string.Empty)
            {
                if (current.Length > 0)
                {
                    sentences.Add(current.ToString());
                    current.Clear();
                }
                sentences.Add("\n");
                continue;
            }

            current.Append(line).Append('\n');

            var trimmed = line.Trim();
            if (trimmed.EndsWith('.') ||
                trimmed.EndsWith('!') ||
                trimmed.EndsWith('?') ||
                trimmed.EndsWith("...", StringComparison.Ordinal))
            {
                sentences.Add(current.ToString());
                current.Clear();
            }
        }

        if (current.Length > 0)
        {
            sentences.Add(current.ToString());
        }

        return sentences;
    }
}
