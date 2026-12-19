using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AudioExtractor.Models;

namespace AudioExtractor.Services;

public record AudioProgressUpdate(double Percent, string TimeProcessed, string Speed, string EtaText);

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
        IProgress<string> logProgress,
        IProgress<AudioProgressUpdate>? percentProgress,
        CancellationToken cancellationToken)
    {
        return Task.Run(async () =>
        {
            Process? process = null;
            try
            {
                // First, get the duration of the video
                double totalDurationSeconds = 0;
                try
                {
                    var durationInfo = await GetVideoDurationAsync(videoFilePath, cancellationToken);
                    totalDurationSeconds = durationInfo;
                    logProgress.Report($"Video duration: {FormatDuration(totalDurationSeconds)}");
                }
                catch
                {
                    logProgress.Report("Could not determine video duration - progress will be indeterminate");
                }

                // Preserve original accented filename inside UTF-8 container/stream metadata
                var originalStem = Path.GetFileNameWithoutExtension(videoFilePath).Replace("\"", "\\\"");

                var args = $"-nostdin -y -err_detect ignore_err -progress pipe:1 -i \"{videoFilePath}\" " +
                           $"-map 0:a:{audioTrackIndex} " +
                           $"{format.FFmpegArgs} " +
                           $"-metadata title=\"{originalStem}\" " +
                           $"-metadata:s:a:0 title=\"{originalStem}\" " +
                           $"\"{outputFilePath}\"";

                logProgress.Report($"Starting extraction: {format.Name} format");
                logProgress.Report($"Extracting audio track #{audioTrackIndex}...");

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
                double currentPercent = 0;
                string currentSpeed = "";
                string currentTime = "";
                var lastReport = DateTime.MinValue;

                // Parse progress from stdout (using -progress pipe:1)
                var stdoutTask = Task.Run(async () =>
                {
                    while (true)
                    {
                        var line = await process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                        if (line == null) break;

                        if (line.StartsWith("out_time_us=") && totalDurationSeconds > 0)
                        {
                            if (long.TryParse(line.AsSpan("out_time_us=".Length), out var outUs))
                            {
                                double currentSeconds = outUs / 1_000_000.0;
                                currentPercent = Math.Clamp((currentSeconds / totalDurationSeconds) * 100.0, 0, 100);
                                currentTime = FormatDuration(currentSeconds);
                            }
                        }
                        else if (line.StartsWith("speed="))
                        {
                            currentSpeed = line.Substring("speed=".Length).Trim();
                        }
                        else if (line.StartsWith("progress="))
                        {
                            var now = DateTime.UtcNow;
                            if ((now - lastReport).TotalMilliseconds >= 250 || line == "progress=end")
                            {
                                lastReport = now;
                                string eta = ComputeEta(totalDurationSeconds, currentPercent, currentSpeed);
                                percentProgress?.Report(new AudioProgressUpdate(currentPercent, currentTime, currentSpeed, eta));
                            }
                        }
                    }
                }, CancellationToken.None);

                // Capture stderr for error messages
                var stderrTask = Task.Run(async () =>
                {
                    while (true)
                    {
                        var line = await process.StandardError.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                        if (line == null) break;
                        errorOutput.AppendLine(line);
                    }
                }, CancellationToken.None);

                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                await stdoutTask.ConfigureAwait(false);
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
                logProgress.Report($"✅ Extraction complete! File size: {fileSizeMB:F2} MB");
                percentProgress?.Report(new AudioProgressUpdate(100, FormatDuration(totalDurationSeconds), currentSpeed, "Complete"));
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

    private async Task<double> GetVideoDurationAsync(string videoFilePath, CancellationToken cancellationToken)
    {
        var args = $"-v quiet -print_format json -show_format \"{videoFilePath}\"";

        var startInfo = new ProcessStartInfo
        {
            FileName = FFprobeExe,
            Arguments = args,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var process = Process.Start(startInfo) ?? throw new Exception("Failed to start ffprobe");
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

        if (process.ExitCode != 0)
            throw new Exception("ffprobe failed");

        using var doc = JsonDocument.Parse(output);
        if (doc.RootElement.TryGetProperty("format", out var format) &&
            format.TryGetProperty("duration", out var durationProp) &&
            double.TryParse(durationProp.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var duration))
        {
            return duration;
        }

        throw new Exception("Could not parse duration");
    }

    private static string FormatDuration(double seconds)
    {
        var ts = TimeSpan.FromSeconds(seconds);
        if (ts.TotalHours >= 1)
            return $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}";
        else
            return $"{ts.Minutes}:{ts.Seconds:D2}";
    }

    private static string ComputeEta(double totalSec, double pct, string speedStr)
    {
        if (totalSec <= 0 || pct <= 0.5 || string.IsNullOrEmpty(speedStr))
            return "Calculating ETA...";

        if (!double.TryParse(speedStr.TrimEnd('x', ' '), NumberStyles.Any, CultureInfo.InvariantCulture, out var speed) || speed <= 0.01)
            return "Calculating ETA...";

        double remainingVideoSec = totalSec * (100.0 - pct) / 100.0;
        var eta = TimeSpan.FromSeconds(remainingVideoSec / speed);

        return eta.TotalHours >= 1
            ? $"~{(int)eta.TotalHours}h {eta.Minutes}m left"
            : $"~{eta.Minutes}m {eta.Seconds:D2}s left";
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
