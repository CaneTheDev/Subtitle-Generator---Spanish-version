using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AudioExtractor.Services;

public sealed class GeminiTranslatorClient
{
    private const string GeminiApiUrlFormat = "https://generativelanguage.googleapis.com/v1beta/models/{0}:generateContent?key={1}";

    private static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly IReadOnlyList<string> _apiKeys;
    private readonly IReadOnlyList<string> _models;
    private readonly int _maxRetries;
    private readonly TimeSpan _retryDelay;
    private readonly TimeSpan _timeout;
    private readonly int[] _deadKeys; // 0 = active, 1 = disabled (401/403)
    private readonly HashSet<string> _deadModelsByKey = new(); // Thread-safe: "keyIndex:modelName" for 404s
    private readonly object _deadModelsLock = new();
    private int _roundRobinIndex = -1;

    public int KeyCount => _apiKeys.Count;

    public GeminiTranslatorClient(
        IReadOnlyList<string> apiKeys,
        string modelChain, // Now accepts comma-separated list: "gemini-3.5-flash-lite,gemini-2.0-flash-exp,gemini-1.5-flash-002"
        string fallbackChain, // Additional fallbacks: "gemini-1.5-pro-002,gemini-hydrogen-lite"
        int maxRetries,
        TimeSpan retryDelay,
        TimeSpan timeout)
    {
        if (apiKeys.Count == 0)
            throw new ArgumentException("At least one API key is required.", nameof(apiKeys));

        _apiKeys = apiKeys;
        
        // Parse comma-separated model chains, filter out Gemma (incompatible with schema)
        var allModels = new List<string>();
        foreach (var chain in new[] { modelChain, fallbackChain })
        {
            if (string.IsNullOrWhiteSpace(chain)) continue;
            
            foreach (var model in chain.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = model.Trim();
                if (string.IsNullOrWhiteSpace(trimmed)) continue;
                
                // Block Gemma models - they reject systemInstruction and responseSchema
                if (trimmed.Contains("gemma", StringComparison.OrdinalIgnoreCase))
                    continue;
                    
                if (!allModels.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                    allModels.Add(trimmed);
            }
        }
        
        if (allModels.Count == 0)
            throw new ArgumentException("At least one valid Gemini model is required (Gemma is not supported).", nameof(modelChain));
        
        _models = allModels;
        _maxRetries = Math.Max(1, maxRetries);
        _retryDelay = retryDelay;
        _timeout = timeout;
        _deadKeys = new int[apiKeys.Count];
    }

    public async Task<string> SendWithRetryAsync(
        string prompt,
        bool expectJson,
        IProgress<string>? log = null,
        CancellationToken ct = default,
        string? systemInstruction = null)
    {
        Exception? lastError = null;
        int numKeys = _apiKeys.Count;

        for (int round = 0; round < _maxRetries; round++)
        {
            ct.ThrowIfCancellationRequested();

            if (round > 0)
            {
                // Cap backoff at 5 seconds to avoid long waits
                var waitTime = TimeSpan.FromSeconds(Math.Min(3 + round, 5));
                log?.Report($"  All keys/models busy; cooling down {waitTime.TotalSeconds:F0}s before round {round + 1}/{_maxRetries}...");
                await Task.Delay(waitTime, ct);
            }

            // Spread requests evenly across all keys (thread-safe for parallel workers)
            int startKey = (Interlocked.Increment(ref _roundRobinIndex) & int.MaxValue) % numKeys;
            bool triedAnyKey = false;

            // Try each model in the waterfall chain
            foreach (var model in _models)
            {
                // For each model, cycle through all API keys
                for (int kOffset = 0; kOffset < numKeys; kOffset++)
                {
                    ct.ThrowIfCancellationRequested();

                    int keyIdx = (startKey + kOffset) % numKeys;
                    if (Volatile.Read(ref _deadKeys[keyIdx]) != 0)
                        continue;

                    // Check if this specific key+model combo is dead (404)
                    string deadKey = $"{keyIdx}:{model}";
                    lock (_deadModelsLock)
                    {
                        if (_deadModelsByKey.Contains(deadKey))
                            continue;
                    }

                    triedAnyKey = true;
                    string apiKey = _apiKeys[keyIdx];
                    string keyLabel = $"key {keyIdx + 1}/{numKeys}";
                    var sw = Stopwatch.StartNew();

                    try
                    {
                        string result = await CallApiAsync(apiKey, model, prompt, systemInstruction, expectJson, log, ct);
                        sw.Stop();
                        log?.Report($"  ✓ Success with {keyLabel} using {model} ({sw.Elapsed.TotalSeconds:F1}s)");
                        return result;
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        sw.Stop();
                        lastError = ex;
                        log?.Report($"  ✗ Failed with {keyLabel} using {model} ({sw.Elapsed.TotalSeconds:F1}s): {ex.Message}");

                        // 401/403 = Bad API key - disable this key globally
                        bool isAuthError =
                            ex.Message.Contains("401", StringComparison.Ordinal) ||
                            ex.Message.Contains("403", StringComparison.Ordinal) ||
                            ex.Message.Contains("PERMISSION_DENIED", StringComparison.OrdinalIgnoreCase);

                        if (isAuthError)
                        {
                            if (Interlocked.Exchange(ref _deadKeys[keyIdx], 1) == 0)
                                log?.Report($"  ⚠ Disabled {keyLabel} globally (401/403 auth error)");
                            continue; // Try next key on same model immediately
                        }

                        // 404 = Model not available FOR THIS SPECIFIC KEY (legacy access varies)
                        bool is404 = ex.Message.Contains("404", StringComparison.Ordinal);
                        
                        if (is404)
                        {
                            lock (_deadModelsLock)
                            {
                                if (_deadModelsByKey.Add(deadKey))
                                    log?.Report($"  ⚠ Blocklisted {model} for {keyLabel} only (404 not found)");
                            }
                            continue; // Try next key on same model immediately
                        }

                        // 429 = Rate limit - DO NOT BLOCKLIST, just try next key/model
                        bool isRateLimit = ex.Message.Contains("429", StringComparison.Ordinal) ||
                                           ex.Message.Contains("RESOURCE_EXHAUSTED", StringComparison.OrdinalIgnoreCase);
                        
                        if (isRateLimit)
                        {
                            // If we have multiple keys, try the next key immediately on same model
                            if (numKeys > 1 && kOffset + 1 < numKeys)
                                continue;
                            // Otherwise skip to next model (no delay)
                            break;
                        }

                        // 503 = Temporary overload - skip to next model immediately (no delay, no blocklist)
                        bool is503 = ex.Message.Contains("503", StringComparison.Ordinal) ||
                                     ex.Message.Contains("UNAVAILABLE", StringComparison.OrdinalIgnoreCase);
                        
                        if (is503)
                        {
                            break; // Skip to next model in waterfall immediately
                        }

                        // Any other error - rethrow
                        throw;
                    }
                }
            }

            if (!triedAnyKey)
                throw lastError ?? new InvalidOperationException("All configured API keys failed with 401/403 auth errors.");
        }

        throw lastError ?? new InvalidOperationException($"All models exhausted after {_maxRetries} retry rounds.");
    }

    private async Task<string> CallApiAsync(
        string apiKey,
        string model,
        string prompt,
        string? systemInstruction,
        bool expectJson,
        IProgress<string>? log,
        CancellationToken ct)
    {
        var genCfg = new GenerationConfigDto
        {
            Temperature = 0.2
        };

        if (expectJson)
        {
            genCfg.ResponseMimeType = "application/json";
            genCfg.ResponseSchema = new ResponseSchemaDto
            {
                Type = "ARRAY",
                Items = new SchemaObjectDto
                {
                    Type = "OBJECT",
                    Properties = new Dictionary<string, SchemaPropertyDto>
                    {
                        ["id"] = new SchemaPropertyDto { Type = "STRING" },
                        ["text"] = new SchemaPropertyDto { Type = "STRING" }
                    },
                    Required = new[] { "id", "text" }
                }
            };
        }

        if ((model.Contains("gemini-4", StringComparison.OrdinalIgnoreCase) ||
             model.Contains("gemini-3", StringComparison.OrdinalIgnoreCase)) &&
            !model.Contains("lite", StringComparison.OrdinalIgnoreCase))
        {
            genCfg.ThinkingConfig = new ThinkingConfigDto { ThinkingLevel = "LOW" };
        }

        var reqBody = new GeminiRequestDto
        {
            SystemInstruction = string.IsNullOrWhiteSpace(systemInstruction)
                ? null
                : new ContentDto { Parts = new[] { new PartDto { Text = systemInstruction } } },
            Contents = new[]
            {
                new ContentDto
                {
                    Parts = new[] { new PartDto { Text = prompt } }
                }
            },
            GenerationConfig = genCfg
        };

        string jsonPayload = JsonSerializer.Serialize(reqBody, JsonOptions);
        string url = string.Format(GeminiApiUrlFormat, Uri.EscapeDataString(model), Uri.EscapeDataString(apiKey));

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json")
        };

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(_timeout);

        HttpResponseMessage response;
        try
        {
            response = await SharedHttpClient.SendAsync(request, timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"API request timed out after {_timeout.TotalSeconds:F0}s");
        }

        using (response)
        {
            string body = await response.Content.ReadAsStringAsync(timeoutCts.Token);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"API returned status {(int)response.StatusCode}: {body}");
            }

            var geminiResp = JsonSerializer.Deserialize<GeminiResponseDto>(body)
                ?? throw new InvalidOperationException("Failed to parse API response JSON.");

            if (geminiResp.Error is not null)
            {
                throw new InvalidOperationException($"API error ({geminiResp.Error.Code}): {geminiResp.Error.Message}");
            }

            if (geminiResp.Candidates is null || geminiResp.Candidates.Length == 0 ||
                geminiResp.Candidates[0].Content?.Parts is null || geminiResp.Candidates[0].Content!.Parts!.Length == 0)
            {
                throw new InvalidOperationException("Empty response from API.");
            }

            var candidate = geminiResp.Candidates[0];
            if (string.Equals(candidate.FinishReason, "MAX_TOKENS", StringComparison.Ordinal))
            {
                log?.Report("  ⚠ Response hit MAX_TOKENS; JSON repair/retry will catch remaining lines");
            }

            var sb = new StringBuilder();
            foreach (var part in candidate.Content!.Parts!)
            {
                if (part.Thought != true && part.Text is not null)
                {
                    sb.Append(part.Text);
                }
            }

            return sb.ToString().Trim();
        }
    }

    private sealed class GeminiRequestDto
    {
        [JsonPropertyName("systemInstruction")]
        public ContentDto? SystemInstruction { get; set; }

        [JsonPropertyName("contents")]
        public ContentDto[] Contents { get; set; } = Array.Empty<ContentDto>();

        [JsonPropertyName("generationConfig")]
        public GenerationConfigDto? GenerationConfig { get; set; }
    }

    private sealed class GenerationConfigDto
    {
        [JsonPropertyName("temperature")]
        public double? Temperature { get; set; }

        [JsonPropertyName("responseMimeType")]
        public string? ResponseMimeType { get; set; }

        [JsonPropertyName("responseSchema")]
        public ResponseSchemaDto? ResponseSchema { get; set; }

        [JsonPropertyName("thinkingConfig")]
        public ThinkingConfigDto? ThinkingConfig { get; set; }
    }

    private sealed class ResponseSchemaDto
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = string.Empty;

        [JsonPropertyName("items")]
        public SchemaObjectDto? Items { get; set; }
    }

    private sealed class SchemaObjectDto
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = string.Empty;

        [JsonPropertyName("properties")]
        public Dictionary<string, SchemaPropertyDto> Properties { get; set; } = new();

        [JsonPropertyName("required")]
        public string[] Required { get; set; } = Array.Empty<string>();
    }

    private sealed class SchemaPropertyDto
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = string.Empty;
    }

    private sealed class ThinkingConfigDto
    {
        [JsonPropertyName("thinkingLevel")]
        public string? ThinkingLevel { get; set; }
    }

    private sealed class ContentDto
    {
        [JsonPropertyName("parts")]
        public PartDto[]? Parts { get; set; }
    }

    private sealed class PartDto
    {
        [JsonPropertyName("text")]
        public string? Text { get; set; }

        [JsonPropertyName("thought")]
        public bool? Thought { get; set; }
    }

    private sealed class GeminiResponseDto
    {
        [JsonPropertyName("candidates")]
        public CandidateDto[]? Candidates { get; set; }

        [JsonPropertyName("error")]
        public ApiErrorDto? Error { get; set; }
    }

    private sealed class CandidateDto
    {
        [JsonPropertyName("content")]
        public ContentDto? Content { get; set; }

        [JsonPropertyName("finishReason")]
        public string? FinishReason { get; set; }
    }

    private sealed class ApiErrorDto
    {
        [JsonPropertyName("message")]
        public string Message { get; set; } = string.Empty;

        [JsonPropertyName("code")]
        public int Code { get; set; }
    }
}
