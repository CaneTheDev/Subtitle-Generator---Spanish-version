namespace AudioExtractor.Models;

public class VideoPreset
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string VideoCodec { get; set; } = string.Empty;
    public string CodecArgs { get; set; } = string.Empty;
    public bool RequiresQsv { get; set; }
    public bool IsRecommended { get; set; }

    public string DisplayName => IsRecommended ? $"{Name} (Recommended)" : Name;
}

public static class VideoPresets
{
    public static List<VideoPreset> GetAvailable(bool hasH264Qsv, bool hasHevcQsv)
    {
        var list = new List<VideoPreset>();

        if (hasH264Qsv)
        {
            list.Add(new VideoPreset
            {
                Id = "h264_qsv",
                Name = "[GPU] Universal MP4 — Core i5 Fast (H.264 QSV)",
                Description = "Hardware accelerated (Intel iGPU). Plays on ANY browser & ANY TV. Fast encoding (~3-5 min/ep, ~400-500 MB). Best for 100+ episodes.",
                VideoCodec = "h264_qsv",
                CodecArgs = "-c:v h264_qsv -preset slow -global_quality 27 -look_ahead 1 -pix_fmt nv12",
                RequiresQsv = true,
                IsRecommended = true
            });
        }

        list.Add(new VideoPreset
        {
            Id = "libx264",
            Name = "[CPU] Universal MP4 — Best Quality (H.264 CPU)",
            Description = "CPU encoding (~90% CPU usage). Plays on ANY browser & ANY TV. Better quality-per-MB than QSV (~8-12 min/ep, ~350-450 MB). Use for overnight batches.",
            VideoCodec = "libx264",
            CodecArgs = "-c:v libx264 -preset medium -crf 22 -profile:v high -level 4.1 -pix_fmt yuv420p",
            RequiresQsv = false,
            IsRecommended = !hasH264Qsv
        });

        if (hasHevcQsv)
        {
            list.Add(new VideoPreset
            {
                Id = "hevc_qsv",
                Name = "[GPU] Compact Archive MP4 — Core i5 Fast (H.265 QSV)",
                Description = "Hardware accelerated (Intel iGPU). Smallest fast files (~400-480 MB, ~30% smaller than H.264). Great for TVs/VLC/phones; some PC browsers need HEVC extension.",
                VideoCodec = "hevc_qsv",
                CodecArgs = "-c:v hevc_qsv -preset slow -global_quality 28 -tag:v hvc1 -pix_fmt nv12",
                RequiresQsv = true,
                IsRecommended = false
            });
        }

        list.Add(new VideoPreset
        {
            Id = "libx265",
            Name = "[CPU] Compact Archive MP4 — Smallest Size (H.265 CPU)",
            Description = "CPU encoding (~95% CPU usage). Maximum space savings (~320-420 MB), very slow (~15-25 min/ep). Best for overnight runs where file size matters most.",
            VideoCodec = "libx265",
            CodecArgs = "-c:v libx265 -preset medium -crf 24 -tag:v hvc1 -pix_fmt yuv420p",
            RequiresQsv = false,
            IsRecommended = false
        });

        return list;
    }
}
