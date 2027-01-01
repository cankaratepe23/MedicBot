using System;

namespace MedicBot.Model;

public class RecentAudioTrack
{
    public AudioTrack? AudioTrack { get; set; }
    public long Count { get; set; }

    public override string ToString()
    {
        return AudioTrack?.ToString() ?? "";
    }
}
