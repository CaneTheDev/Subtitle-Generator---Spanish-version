namespace AudioExtractor.Models;

public class AudioTrackInfo
{
    public int Index { get; set; }
    public string Language { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Codec { get; set; } = string.Empty;
    public string Channels { get; set; } = string.Empty;
    public string SampleRate { get; set; } = string.Empty;

    public string DisplayName => string.IsNullOrEmpty(Language) 
        ? $"Track {Index}: {Codec} ({Channels})"
        : $"Track {Index}: {Language.ToUpper()} - {Codec} ({Channels})";
}
