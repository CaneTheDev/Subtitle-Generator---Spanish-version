namespace AudioExtractor.Services;

public static class FFmpegLocator
{
    public static string FFmpegPath => ResolveExe("ffmpeg.exe");
    public static string FFprobePath => ResolveExe("ffprobe.exe");

    public static bool IsBundled =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "ffmpeg", "ffmpeg.exe"));

    private static string ResolveExe(string exeName)
    {
        // First check for bundled version in ffmpeg\ subfolder
        var bundled = Path.Combine(AppContext.BaseDirectory, "ffmpeg", exeName);
        if (File.Exists(bundled))
            return bundled;

        // Fall back to system PATH
        return Path.GetFileNameWithoutExtension(exeName);
    }
}
