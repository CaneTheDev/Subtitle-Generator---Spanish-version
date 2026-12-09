using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using AudioExtractor.Models;

namespace AudioExtractor.Services;

public class VideoProbeInfo
{
    public double DurationSeconds { get; set; }
    public string AudioCodec { get; set; } = string.Empty;
    public int AudioChannels { get; set; }
}

public record VideoProgressUpdate(double Percent, string Speed, string EtaText);

public class OptimizationResourceOptions
{
    public int MaxCpuThreads { get; init; } = 0;
    public ProcessPriorityClass Priority { get; init; } = ProcessPriorityClass.BelowNormal;
    public string CpuSpeedPreset { get; init; } = "fast";
}

public class VideoOptimizerService
{
    public Task<(bool hasH264Qsv, bool hasHevcQsv, bool is64Bit)> InspectEnvironmentAsync()
    {
        return Task.Run(async () =>
        {
            try
            {
                var verPsi = new ProcessStartInfo(FFmpegLocator.FFmpegPath, "-version")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var verProc = Process.Start(verPsi);
                if (verProc == null) return (false, false, false);

                var verOut = await verProc.StandardOutput.ReadToEndAsync();
                await verProc.WaitForExitAsync();

                bool is64Bit = Environment.Is64BitOperatingSystem &&
                               (FFmpegLocator.IsBundled || !verOut.Contains("win32", StringComparison.OrdinalIgnoreCase));

                var encPsi = new ProcessStartInfo(FFmpegLocator.FFmpegPath, "-hide_banner -encoders")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var encProc = Process.Start(encPsi);
                if (encProc == null) return (false, false, is64Bit);

                var encOut = await encProc.StandardOutput.ReadToEndAsync();
                await encProc.WaitForExitAsync();

                bool hasH264 = encOut.Contains("h264_qsv", StringComparison.OrdinalIgnoreCase) && await TestEncoderAsync("h264_qsv");
                bool hasHevc = encOut.Contains("hevc_qsv", StringComparison.OrdinalIgnoreCase) && await TestEncoderAsync("hevc_qsv");

                return (hasH264, hasHevc, is64Bit);
            }
            catch
            {
                return (false, false, false);
            }
        });
    }

    private static async Task<bool> TestEncoderAsync(string encoder)
    {
        try
        {
            // Explicit format=nv12 prevents false negatives on Intel QSV drivers
            var psi = new ProcessStartInfo(FFmpegLocator.FFmpegPath,
                $"-hide_banner -loglevel error -f lavfi -i color=black:s=128x128:d=0.1,format=nv12 -c:v {encoder} -f null -")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null) return false;

            await proc.WaitForExitAsync();
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public Task<VideoProbeInfo> ProbeVideoAsync(string inputPath, CancellationToken ct)
    {
        return Task.Run(async () =>
        {
            var info = new VideoProbeInfo();
            var psi = new ProcessStartInfo(FFmpegLocator.FFprobePath,
                $"-v quiet -print_format json -show_format -show_streams \"{inputPath}\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start ffprobe.");
            var json = await proc.StandardOutput.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);

            using var doc = JsonDocument.Parse(json);

            if (doc.RootElement.TryGetProperty("format", out var fmt) &&
                fmt.TryGetProperty("duration", out var durProp) &&
                double.TryParse(durProp.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var dur))
            {
                info.DurationSeconds = dur;
            }

            if (doc.RootElement.TryGetProperty("streams", out var streams))
            {
                foreach (var s in streams.EnumerateArray())
                {
                    if (s.TryGetProperty("codec_type", out var ctProp) && ctProp.GetString() == "audio")
                    {
                        info.AudioCodec = s.TryGetProperty("codec_name", out var ac) ? ac.GetString() ?? "" : "";
                        info.AudioChannels = s.TryGetProperty("channels", out var ch) ? ch.GetInt32() : 2;
                        break;
                    }
                }
            }

            return info;
        }, ct);
    }

    public Task<(bool success, string message)> OptimizeVideoAsync(
        string inputPath,
        string outputPath,
        VideoPreset preset,
        OptimizationResourceOptions resources,
        IProgress<VideoProgressUpdate>? progress,
        IProgress<string>? logProgress,
        CancellationToken ct)
    {
        return Task.Run(async () =>
        {
            var tempOutput = outputPath + ".tmp.mp4";
            SafeDeleteFile(tempOutput);

            Process? proc = null;
            try
            {
                var probe = await ProbeVideoAsync(inputPath, ct);

                string audioArgs = probe.AudioCodec.Equals("aac", StringComparison.OrdinalIgnoreCase) && probe.AudioChannels <= 2
                    ? "-c:a copy"
                    : "-c:a aac -b:a 128k -ac 2";

                // Apply chosen speed preset to BOTH QSV and CPU encoders (drop slow look_ahead on fast modes)
                string codecArgs = preset.CodecArgs;
                if (preset.RequiresQsv)
                {
                    string qsvPreset = resources.CpuSpeedPreset == "veryfast" ? "veryfast" : resources.CpuSpeedPreset;
                    codecArgs = codecArgs.Replace("-preset slow", $"-preset {qsvPreset}");
                    if (qsvPreset is "veryfast" or "fast")
                        codecArgs = codecArgs.Replace("-look_ahead 1 ", "");
                }
                else
                {
                    codecArgs = codecArgs.Replace("-preset medium", $"-preset {resources.CpuSpeedPreset}");
                }

                string threadArgs = resources.MaxCpuThreads > 0 ? $"-threads {resources.MaxCpuThreads}" : "-threads 0";

                // -hwaccel auto offloads input decoding to Intel iGPU when supported
                string args =
                    $"-y -err_detect ignore_err -hwaccel auto -i \"{inputPath}\" " +
                    $"-map 0:v:0 -map 0:a:0? -sn -dn " +
                    $"{codecArgs} {threadArgs} {audioArgs} -movflags +faststart " +
                    $"-progress pipe:1 -nostats \"{tempOutput}\"";

                logProgress?.Report($"Encoder: {preset.VideoCodec} ({resources.CpuSpeedPreset}) | Audio: {(audioArgs == "-c:a copy" ? "Copy AAC" : "AAC 128k")}");

                var psi = new ProcessStartInfo(FFmpegLocator.FFmpegPath, args)
                {
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start ffmpeg.");

                try { proc.PriorityClass = resources.Priority; } catch { }

                // Cancel safely on background thread: send 'q' first, then Kill only if needed
                using var reg = ct.Register(() =>
                {
                    var p = proc;
                    if (p == null) return;
                    Task.Run(() =>
                    {
                        try
                        {
                            if (!p.HasExited)
                            {
                                p.StandardInput.WriteLine("q");
                                p.StandardInput.Flush();
                                if (!p.WaitForExit(1500) && !p.HasExited)
                                {
                                    p.Kill(entireProcessTree: true);
                                }
                            }
                        }
                        catch { }
                    });
                });

                var stderrTask = proc.StandardError.ReadToEndAsync(CancellationToken.None);

                double currentPct = 0;
                string currentSpeed = "";
                var lastReport = DateTime.MinValue;

                while (true)
                {
                    var line = await proc.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false);
                    if (line == null) break;

                    if (line.StartsWith("out_time_us=") &&
                        long.TryParse(line.AsSpan("out_time_us=".Length), out var outUs) &&
                        probe.DurationSeconds > 0)
                    {
                        currentPct = Math.Clamp((outUs / 1_000_000.0) / probe.DurationSeconds * 100.0, 0, 100);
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
                            progress?.Report(new VideoProgressUpdate(currentPct, currentSpeed, ComputeEta(probe.DurationSeconds, currentPct, currentSpeed)));
                        }
                    }
                }

                await proc.WaitForExitAsync(ct).ConfigureAwait(false);
                var stderr = await stderrTask.ConfigureAwait(false);

                if (ct.IsCancellationRequested)
                {
                    SafeDeleteFile(tempOutput);
                    return (false, "Cancelled by user.");
                }

                if (proc.ExitCode != 0 || !File.Exists(tempOutput))
                {
                    SafeDeleteFile(tempOutput);
                    return (false, $"FFmpeg failed (code {proc.ExitCode}): {stderr.Split('\n').LastOrDefault()}");
                }

                SafeDeleteFile(outputPath);
                File.Move(tempOutput, outputPath);

                progress?.Report(new VideoProgressUpdate(100, currentSpeed, "Done"));

                double oldMb = new FileInfo(inputPath).Length / (1024.0 * 1024.0);
                double newMb = new FileInfo(outputPath).Length / (1024.0 * 1024.0);

                return (true, $"{oldMb:F0} MB → {newMb:F0} MB (saved {Math.Max(0, 100 - (newMb / oldMb * 100)):F0}%)");
            }
            catch (OperationCanceledException)
            {
                try { if (proc != null && !proc.HasExited) proc.WaitForExit(2000); } catch { }
                SafeDeleteFile(tempOutput);
                return (false, "Cancelled.");
            }
            catch (Exception ex)
            {
                try { if (proc != null && !proc.HasExited) proc.WaitForExit(2000); } catch { }
                SafeDeleteFile(tempOutput);
                return (false, ex.Message);
            }
            finally
            {
                proc?.Dispose();
            }
        }, CancellationToken.None); // Never abort Task.Run prematurely before cleanup finishes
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

    private static string ComputeEta(double totalSec, double pct, string speedStr)
    {
        if (totalSec <= 0 || pct <= 0.5 || string.IsNullOrEmpty(speedStr)) return "Calculating ETA...";

        if (!double.TryParse(speedStr.TrimEnd('x', ' '), NumberStyles.Any, CultureInfo.InvariantCulture, out var speed) || speed <= 0.01)
            return "Calculating ETA...";

        double remainingVideoSec = totalSec * (100.0 - pct) / 100.0;
        var eta = TimeSpan.FromSeconds(remainingVideoSec / speed);

        return eta.TotalHours >= 1
            ? $"~{(int)eta.TotalHours}h {eta.Minutes}m left"
            : $"~{eta.Minutes}m {eta.Seconds:D2}s left";
    }
}
