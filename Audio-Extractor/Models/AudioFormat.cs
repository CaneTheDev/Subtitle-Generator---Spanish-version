namespace AudioExtractor.Models;

public class AudioFormat
{
    public string Name { get; set; } = string.Empty;
    public string Extension { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string FFmpegArgs { get; set; } = string.Empty;
    public bool IsRecommended { get; set; }

    public string DisplayName => IsRecommended ? $"{Name} (Recommended)" : Name;
}

public static class AudioFormats
{
    public static List<AudioFormat> All { get; } = new()
    {
        new AudioFormat
        {
            Name = "Opus",
            Extension = ".ogg",
            Description = "Best for Kaggle uploads - Smallest files (~14-22 MB/hour) with crisp speech quality",
            FFmpegArgs = "-vn -sn -dn -ac 1 -ar 16000 -c:a libopus -b:a 48k",
            IsRecommended = true
        },
        new AudioFormat
        {
            Name = "MP3",
            Extension = ".mp3",
            Description = "Universal compatibility - Works everywhere (~29 MB/hour)",
            FFmpegArgs = "-vn -sn -dn -ac 1 -ar 16000 -c:a libmp3lame -b:a 64k",
            IsRecommended = false
        },
        new AudioFormat
        {
            Name = "FLAC",
            Extension = ".flac",
            Description = "Maximum accuracy - Lossless compression (~40-55 MB/hour)",
            FFmpegArgs = "-vn -sn -dn -ac 1 -ar 16000 -c:a flac",
            IsRecommended = false
        }
    };

    public static AudioFormat GetRecommended() => All.First(f => f.IsRecommended);
}
