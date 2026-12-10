using System.Text.Json.Serialization;

namespace AudioExtractor.Models;

public sealed class SrtEntry
{
    public string Index { get; set; } = string.Empty;
    public string Timestamp { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
}

public sealed class SubtitleItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;
}

public sealed class TranslatorSettings
{
    public List<string> ApiKeys { get; set; } = new();
    public string DefaultModel { get; set; } = "gemini-3.5-flash-lite";
    public string FallbackModel { get; set; } = "gemini-3.1-flash-lite";
    public int EntriesPerChunk { get; set; } = 80;
    public int SentencesPerChunk { get; set; } = 100;
    public int MaxRetries { get; set; } = 4;
    public int RetryDelaySeconds { get; set; } = 5;
    public int TimeoutSeconds { get; set; } = 180;
    public string LastOutputFolder { get; set; } = string.Empty;
}

public static class GeminiModelPresets
{
    public static readonly IReadOnlyList<string> Models = new[]
    {
        "gemini-3.5-flash-lite",
        "gemini-3.1-flash-lite",
        "gemini-4-hydrogen",
        "gemini-3.8-flash",
        "gemini-3.6-flash",
        "gemini-flash-latest"
    };
}
