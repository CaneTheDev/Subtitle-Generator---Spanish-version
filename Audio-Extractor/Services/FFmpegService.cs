using System.Diagnostics;
using System.Text;
using System.Text.Json;
using AudioExtractor.Models;

namespace AudioExtractor.Services;

public class FFmpegService
{
    private static string FFmpegExe => FFmpegLocator.FFmpegPath;
    private static string FFprobeExe => FFmpegLocator.FFprobePath;

    public Task<List<AudioTrackInfo>> GetAudioTracksAsync(string videoFilePath)
    {
        return Task.Run(async () =>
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

            using var process = Process.Start(startInfo)
                ?? throw new Exception("Failed to start ffprobe");

            var output = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
            await process.WaitForExitAsync().ConfigureAwait(false);

            if (process.ExitCode != 0)
                throw new Exception("ffprobe failed to analyze video file");

            using var doc = JsonDocument.Parse(output);
            var streams = doc.RootElement.GetProperty("streams");

            var index = 0;
            foreach (var stream in streams.EnumerateArray())
            {
                var track = new AudioTrackInfo { Index = index++ };

                if (stream.TryGetProperty("codec_name", out var codec))
                    track.Codec = codec.GetString() ?? "unknown";

                if (stream.TryGetProperty("channels", out var channels))
                    track.Channels = channels.GetInt32() == 1 ? "Mono" :
                                     channels.GetInt32() == 2 ? "Stereo" :
                                     $"{channels.GetInt32()}ch";

                if (stream.TryGetProperty("sample_rate", out var sampleRate))
                    track.SampleRate = sampleRate.GetString() ?? "unknown";

                if (stream.TryGetProperty("tags", out var tags))
                {
                    if (tags.TryGetProperty("language", out var lang))
                        track.Language = lang.GetString() ?? "";

                    if (tags.TryGetProperty("title", out var title))
                        track.Title = title.GetString() ?? "";
                }

                tracks.Add(track);
            }

            return tracks;
        });
    }

    public Task<(bool success, string message)> ExtractAudioAsync(
        string videoFilePath,
        string outputFilePath,
        AudioFormat format,
        int audioTrackIndex,
        IProgress<string> progress,
        CancellationToken cancellationToken)
    {
        return Task.Run(async () =>
        {
            Process? process = null;
            try
            {
                // Preserve original accented filename inside UTF-8 container/stream metadata
                var originalStem = Path.GetFileNameWithoutExtension(videoFilePath).Replace("\"", "\\\"");

                var args = $"-nostdin -y -err_detect ignore_err -i \"{videoFilePath}\" " +
                           $"-map 0:a:{audioTrackIndex} " +
                           $"{format.FFmpegArgs} " +
                           $"-metadata title=\"{originalStem}\" " +
                           $"-metadata:s:a:0 title=\"{originalStem}\" " +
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

                process = Process.Start(startInfo);
                if (process == null)
                    return (false, "Failed to start ffmpeg");

                var errorOutput = new StringBuilder();

                var stderrTask = Task.Run(async () =>
                {
                    while (true)
                    {
                        var line = await process.StandardError.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                        if (line == null) break;

                        errorOutput.AppendLine(line);
                        if (line.Contains("time="))
                        {
                            progress.Report(line.Trim());
                        }
                    }
                }, CancellationToken.None);

                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                await stderrTask.ConfigureAwait(false);

                if (cancellationToken.IsCancellationRequested)
                {
                    SafeDeleteFile(outputFilePath);
                    return (false, "Extraction cancelled");
                }

                if (process.ExitCode != 0)
                {
                    SafeDeleteFile(outputFilePath);
                    return (false, $"FFmpeg failed with exit code {process.ExitCode}:\n{errorOutput}");
                }

                var fileSizeMB = new FileInfo(outputFilePath).Length / 1024.0 / 1024.0;
                progress.Report($"✅ Extraction complete! File size: {fileSizeMB:F2} MB");
                return (true, $"Successfully extracted to: {outputFilePath}");
            }
            catch (OperationCanceledException)
            {
                try { if (process != null && !process.HasExited) { process.Kill(entireProcessTree: true); process.WaitForExit(1500); } } catch { }
                SafeDeleteFile(outputFilePath);
                return (false, "Extraction cancelled");
            }
            catch (Exception ex)
            {
                return (false, $"Error: {ex.Message}");
            }
            finally
            {
                process?.Dispose();
            }
        }, CancellationToken.None);
    }

    public static Task<bool> CheckFFmpegAvailableAsync()
    {
        return Task.Run(async () =>
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = FFmpegExe,
                    Arguments = "-version",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using var process = Process.Start(startInfo);
                if (process == null) return false;

                await process.WaitForExitAsync().ConfigureAwait(false);
                return process.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        });
    }

    private static void SafeDeleteFile(string path)
    {
        for (int i = 0; i < 6; i++)
        {
            try
            {
                if (!File.Exists(path)) return;
                File.Delete(path);
                return;
            }
            catch
            {
                Thread.Sleep(150);
            }
        }
    }
}
