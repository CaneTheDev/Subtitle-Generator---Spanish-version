using System.Diagnostics;
using System.Text;
using System.Text.Json;
using AudioExtractor.Models;

namespace AudioExtractor.Services;

public class FFmpegService
{
    private const string FFmpegExe = "ffmpeg";
    private const string FFprobeExe = "ffprobe";

    public async Task<List<AudioTrackInfo>> GetAudioTracksAsync(string videoFilePath)
    {
        var tracks = new List<AudioTrackInfo>();

        var args = $"-v quiet -print_format json -show_streams -select_streams a \"{videoFilePath}\"";
        
        var startInfo = new ProcessStartInfo
        {
            FileName = FFprobeExe,
            Arguments = args,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var process = Process.Start(startInfo);
        if (process == null)
            throw new Exception("Failed to start ffprobe");

        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();

        if (process.ExitCode != 0)
            throw new Exception("ffprobe failed to analyze video file");

        try
        {
            using var doc = JsonDocument.Parse(output);
            var streams = doc.RootElement.GetProperty("streams");

            var index = 0;
            foreach (var stream in streams.EnumerateArray())
            {
                var track = new AudioTrackInfo
                {
                    Index = index++
                };

                if (stream.TryGetProperty("codec_name", out var codec))
                    track.Codec = codec.GetString() ?? "unknown";

                if (stream.TryGetProperty("channels", out var channels))
                    track.Channels = channels.GetInt32() == 1 ? "Mono" : 
                                   channels.GetInt32() == 2 ? "Stereo" : 
                                   $"{channels.GetInt32()}ch";

                if (stream.TryGetProperty("sample_rate", out var sampleRate))
                    track.SampleRate = sampleRate.GetString() ?? "unknown";

                // Check tags for language and title
                if (stream.TryGetProperty("tags", out var tags))
                {
                    if (tags.TryGetProperty("language", out var lang))
                        track.Language = lang.GetString() ?? "";

                    if (tags.TryGetProperty("title", out var title))
                        track.Title = title.GetString() ?? "";
                }

                tracks.Add(track);
            }
        }
        catch (Exception ex)
        {
            throw new Exception($"Failed to parse ffprobe output: {ex.Message}");
        }

        return tracks;
    }

    public async Task<(bool success, string message)> ExtractAudioAsync(
        string videoFilePath,
        string outputFilePath,
        AudioFormat format,
        int audioTrackIndex,
        IProgress<string> progress,
        CancellationToken cancellationToken)
    {
        try
        {
            // Build ffmpeg command
            var args = $"-nostdin -y -err_detect ignore_err -i \"{videoFilePath}\" " +
                      $"-map 0:a:{audioTrackIndex} " +
                      $"{format.FFmpegArgs} " +
                      $"\"{outputFilePath}\"";

            progress.Report($"Starting extraction: {format.Name} format");
            progress.Report($"Command: ffmpeg {args}");

            var startInfo = new ProcessStartInfo
            {
                FileName = FFmpegExe,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var process = Process.Start(startInfo);
            if (process == null)
                return (false, "Failed to start ffmpeg");

            var errorOutput = new StringBuilder();

            // FFmpeg writes progress to stderr
            _ = Task.Run(async () =>
            {
                while (!process.StandardError.EndOfStream && !cancellationToken.IsCancellationRequested)
                {
                    var line = await process.StandardError.ReadLineAsync(cancellationToken);
                    if (line != null)
                    {
                        errorOutput.AppendLine(line);
                        
                        // Report progress updates
                        if (line.Contains("time="))
                        {
                            progress.Report(line.Trim());
                        }
                    }
                }
            }, cancellationToken);

            await process.WaitForExitAsync(cancellationToken);

            if (cancellationToken.IsCancellationRequested)
            {
                try { process.Kill(); } catch { }
                if (File.Exists(outputFilePath))
                    File.Delete(outputFilePath);
                return (false, "Extraction cancelled");
            }

            if (process.ExitCode != 0)
            {
                return (false, $"FFmpeg failed with exit code {process.ExitCode}:\n{errorOutput}");
            }

            var fileInfo = new FileInfo(outputFilePath);
            var fileSizeMB = fileInfo.Length / 1024.0 / 1024.0;
            
            progress.Report($"✅ Extraction complete! File size: {fileSizeMB:F2} MB");
            return (true, $"Successfully extracted to: {outputFilePath}");
        }
        catch (OperationCanceledException)
        {
            if (File.Exists(outputFilePath))
                File.Delete(outputFilePath);
            return (false, "Extraction cancelled");
        }
        catch (Exception ex)
        {
            return (false, $"Error: {ex.Message}");
        }
    }

    public static async Task<bool> CheckFFmpegAvailableAsync()
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = FFmpegExe,
                Arguments = "-version",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            };

            using var process = Process.Start(startInfo);
            if (process == null)
                return false;

            await process.WaitForExitAsync();
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
