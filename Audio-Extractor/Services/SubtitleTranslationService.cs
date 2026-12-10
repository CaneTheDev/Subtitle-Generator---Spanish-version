using System.Text;
using System.Text.Json;
using AudioExtractor.Models;

namespace AudioExtractor.Services;

public sealed class SrtTranslator
{
    private const string SystemPrompt =
        "You are an expert Mexican/Spanish-to-English TV subtitle translator. " +
        "Translate EVERY item in the input JSON array from Spanish into natural, idiomatic spoken English. " +
        "RULES: " +
        "(1) Return a JSON array with the EXACT same \"id\" values for every item—never merge or skip items. " +
        "(2) Translate ALL Spanish dialogue, including short exclamations ('¿Qué?' -> 'What?', '¡Sí!' -> 'Yes!', '¡Claro!' -> 'Of course!'). " +
        "(3) Keep character names (e.g., Iván, Lucrecia, Saúl) unchanged. " +
        "(4) Adapt slang, euphemisms, and idioms into natural English equivalents.";

    private readonly GeminiTranslatorClient _client;
    private readonly int _entriesPerChunk;

    public SrtTranslator(GeminiTranslatorClient client, int entriesPerChunk)
    {
        _client = client;
        _entriesPerChunk = Math.Max(1, entriesPerChunk);
    }

    public async Task<List<SrtEntry>> TranslateAsync(
        List<SrtEntry> entries,
        IProgress<string>? log = null,
        IProgress<double>? chunkProgress = null,
        CancellationToken ct = default)
    {
        log?.Report($"Found {entries.Count} subtitle entries");
        if (entries.Count == 0)
        {
            chunkProgress?.Report(100);
            return entries;
        }

        var reader = new SrtReader();
        var chunks = reader.SplitIntoChunks(entries, _entriesPerChunk);
        int workers = Math.Clamp(_client.KeyCount, 1, 3); // Reduced from 5 to 3 to prevent cascade storms

        log?.Report($"Split into {chunks.Count} JSON chunk(s) ({_entriesPerChunk} entries/chunk, {workers} parallel worker(s))");

        var chunkOutputs = new List<SrtEntry>[chunks.Count];
        int completedChunks = 0;

        using var sem = new SemaphoreSlim(workers);
        var tasks = new Task[chunks.Count];

        for (int i = 0; i < chunks.Count; i++)
        {
            int idx = i;
            var chunk = chunks[idx];

            tasks[idx] = Task.Run(async () =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    ct.ThrowIfCancellationRequested();
                    string label = $"{idx + 1}/{chunks.Count}";
                    log?.Report($"Translating chunk {label} ({chunk.Count} entries)...");

                    var items = reader.ToSubtitleItems(chunk);
                    var translatedMap = await TranslateItemsWithVerificationAsync(items, label, log, ct);

                    var updatedList = new List<SrtEntry>(chunk.Count);
                    foreach (var entry in chunk)
                    {
                        var updated = new SrtEntry
                        {
                            Index = entry.Index,
                            Timestamp = entry.Timestamp,
                            Text = entry.Text
                        };

                        if (translatedMap.TryGetValue(entry.Index, out var tr) && !string.IsNullOrWhiteSpace(tr))
                        {
                            updated.Text = tr.Trim();
                        }

                        updatedList.Add(updated);
                    }

                    chunkOutputs[idx] = updatedList;
                    int done = Interlocked.Increment(ref completedChunks);
                    chunkProgress?.Report((done / (double)chunks.Count) * 100.0);
                }
                finally
                {
                    sem.Release();
                }
            }, ct);
        }

        await Task.WhenAll(tasks);

        var translatedEntries = new List<SrtEntry>(entries.Count);
        foreach (var part in chunkOutputs)
        {
            translatedEntries.AddRange(part);
        }

        return translatedEntries;
    }

    private async Task<Dictionary<string, string>> TranslateItemsWithVerificationAsync(
        List<SubtitleItem> items,
        string label,
        IProgress<string>? log,
        CancellationToken ct)
    {
        var resultMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var pending = items;

        for (int pass = 1; pass <= 3 && pending.Count > 0; pass++)
        {
            ct.ThrowIfCancellationRequested();

            if (pass > 1)
            {
                log?.Report($"  ↻ [{label}] Retry pass {pass} for {pending.Count} missed/untranslated line(s)...");
            }

            string itemsJson = JsonSerializer.Serialize(pending);
            string prompt = $"Translate these Spanish subtitle items to natural English JSON:\n{itemsJson}";

            string rawResp = await _client.SendWithRetryAsync(prompt, expectJson: true, log, ct, SystemPrompt);
            rawResp = StripMarkdownFences(rawResp);

            List<SubtitleItem>? outItems;
            try
            {
                outItems = JsonSerializer.Deserialize<List<SubtitleItem>>(rawResp);
            }
            catch (JsonException ex)
            {
                log?.Report($"  ⚠ [{label}] JSON parse failed on pass {pass} ({ex.Message}); splitting batch...");
                if (pending.Count > 10)
                {
                    int mid = pending.Count / 2;
                    var left = await TranslateItemsWithVerificationAsync(pending.GetRange(0, mid), label + "a", log, ct);
                    var right = await TranslateItemsWithVerificationAsync(pending.GetRange(mid, pending.Count - mid), label + "b", log, ct);

                    foreach (var kv in left) resultMap[kv.Key] = kv.Value;
                    foreach (var kv in right) resultMap[kv.Key] = kv.Value;
                    return resultMap;
                }
                continue;
            }

            if (outItems is not null)
            {
                foreach (var item in outItems)
                {
                    resultMap[item.Id] = item.Text;
                }
            }

            var nextPending = new List<SubtitleItem>();
            foreach (var orig in pending)
            {
                if (!resultMap.TryGetValue(orig.Id, out var tr) || LooksUntranslated(orig.Text, tr))
                {
                    nextPending.Add(orig);
                }
            }

            pending = nextPending;
        }

        if (pending.Count > 0)
        {
            log?.Report($"  ⚠ [{label}] {pending.Count} line(s) matched original after 3 passes");
        }
        else
        {
            log?.Report($"  ✓ [{label}] All {items.Count} entries verified translated & ID-aligned");
        }

        return resultMap;
    }

    private static string StripMarkdownFences(string raw)
    {
        var s = raw.Trim();
        if (s.StartsWith("```json", StringComparison.OrdinalIgnoreCase))
            s = s[7..];
        else if (s.StartsWith("```", StringComparison.Ordinal))
            s = s[3..];

        if (s.EndsWith("```", StringComparison.Ordinal))
            s = s[..^3];

        return s.Trim();
    }

    private static bool LooksUntranslated(string orig, string translated)
    {
        var o = orig.Trim();
        var t = translated.Trim();

        if (string.IsNullOrEmpty(t))
            return true;

        if (!string.Equals(o, t, StringComparison.OrdinalIgnoreCase))
            return false;

        // Only flag 3+ word sentences so character names like "Iván." don't trigger retries
        int wordCount = o.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        return wordCount >= 3;
    }
}

public sealed class TxtTranslator
{
    private readonly GeminiTranslatorClient _client;
    private readonly int _sentencesPerChunk;

    public TxtTranslator(GeminiTranslatorClient client, int sentencesPerChunk)
    {
        _client = client;
        _sentencesPerChunk = Math.Max(1, sentencesPerChunk);
    }

    public async Task<string> TranslateAsync(
        string content,
        IProgress<string>? log = null,
        IProgress<double>? chunkProgress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(content))
        {
            chunkProgress?.Report(100);
            return string.Empty;
        }

        var reader = new TxtReader();
        var chunks = reader.SplitIntoChunks(content, _sentencesPerChunk);
        log?.Report($"Split into {chunks.Count} chunk(s)");

        var translatedChunks = new List<string>(chunks.Count);

        for (int i = 0; i < chunks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            log?.Report($"Translating TXT chunk {i + 1}/{chunks.Count}...");
            string prompt = "Translate this Spanish TV script text into natural, fluent English. Return ONLY the translated text:\n\n" + chunks[i];
            string translatedText = await _client.SendWithRetryAsync(prompt, expectJson: false, log, ct);
            translatedChunks.Add(translatedText);

            chunkProgress?.Report(((i + 1) / (double)chunks.Count) * 100.0);
        }

        return string.Join("\n", translatedChunks);
    }
}

public static class TranslatorSettingsService
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AudioExtractor",
        "translator-settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static TranslatorSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath, Encoding.UTF8);
                var settings = JsonSerializer.Deserialize<TranslatorSettings>(json);
                if (settings is not null)
                {
                    return settings;
                }
            }
        }
        catch
        {
        }

        return new TranslatorSettings();
    }

    public static void Save(TranslatorSettings settings)
    {
        try
        {
            string? dir = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(SettingsPath, json, Encoding.UTF8);
        }
        catch
        {
        }
    }

    public static (List<string> ApiKeys, string? DefaultModel, string? FallbackModel, Dictionary<string, int> IntSettings) ParseEnvFile(string filePath)
    {
        var apiKeys = new List<string>();
        string? defaultModel = null;
        string? fallbackModel = null;
        var intSettings = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawLine in File.ReadAllLines(filePath))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
                continue;

            int eqIdx = line.IndexOf('=');
            if (eqIdx <= 0)
                continue;

            string key = line[..eqIdx].Trim();
            string val = line[(eqIdx + 1)..].Trim();

            if (!val.StartsWith('"') && !val.StartsWith('\''))
            {
                int hashIdx = val.IndexOf(" #", StringComparison.Ordinal);
                if (hashIdx >= 0)
                {
                    val = val[..hashIdx].Trim();
                }
            }
            else if (val.Length >= 2 && ((val.StartsWith('"') && val.EndsWith('"')) || (val.StartsWith('\'') && val.EndsWith('\''))))
            {
                val = val[1..^1];
            }

            if (string.IsNullOrWhiteSpace(val))
                continue;

            if (key.StartsWith("GOOGLE_API_KEY", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("GEMINI_API_KEY", StringComparison.OrdinalIgnoreCase))
            {
                if (!apiKeys.Contains(val, StringComparer.Ordinal))
                {
                    apiKeys.Add(val);
                }
            }
            else if (key.Equals("GEMINI_MODEL", StringComparison.OrdinalIgnoreCase))
            {
                defaultModel = val;
            }
            else if (key.Equals("GEMINI_FALLBACK_MODEL", StringComparison.OrdinalIgnoreCase))
            {
                fallbackModel = val;
            }
            else if (int.TryParse(val, out int parsed))
            {
                intSettings[key] = parsed;
            }
        }

        return (apiKeys, defaultModel, fallbackModel, intSettings);
    }
}
