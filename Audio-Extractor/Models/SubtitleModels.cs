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
    public string Model1 { get; set; } = "gemini-3.5-flash-lite";
    public string Model2 { get; set; } = "gemini-3.6-flash";
    public string Model3 { get; set; } = "gemini-3.5-flash";
    public string Model4 { get; set; } = ""; // Empty by default - only use 3 models
    public int EntriesPerChunk { get; set; } = 80;
    public int SentencesPerChunk { get; set; } = 100;
    public int MaxRetries { get; set; } = 4;
    public int RetryDelaySeconds { get; set; } = 3;
    public int TimeoutSeconds { get; set; } = 60; // Reduced from 180 to 60 to prevent stalled requests
    public string LastOutputFolder { get; set; } = string.Empty;
}

public static class GeminiModelPresets
{
    public static readonly IReadOnlyList<string> Models = new[]
    {
        // Verified working models (tested and available as of now)
        "gemini-3.5-flash-lite",
        "gemini-3.6-flash",
        "gemini-3.5-flash",
        
        // Often overloaded but worth trying
        "gemini-3.1-flash-lite",
        "gemini-4-hydrogen",
        "gemini-3.8-flash",
        "gemini-flash-latest",
        
        // Note: gemini-2.5-flash is RETIRED (404) - removed from defaults
    };
}
