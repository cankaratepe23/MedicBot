namespace MedicBot.Options;

/// <summary>Both programs belong to FFmpeg. Uploads work without them, but are checked less well and never made smaller.</summary>
public class UploadOptions
{
    public const string SectionName = "Uploads";

    public string FfmpegPath { get; set; } = "ffmpeg";
    public string FfprobePath { get; set; } = "ffprobe";
}
