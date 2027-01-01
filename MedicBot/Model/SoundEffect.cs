using System.Collections.Immutable;
using Lavalink4NET.Protocol.Models.Filters;

namespace MedicBot.Model;

/// <summary>A way to change how a sound is played, made with Lavalink's own filters.</summary>
public sealed record SoundEffect(string Name, string Description, PlayerFilterMapModel Filters)
{
    public static readonly SoundEffect Nightcore = new("nightcore", "faster and higher", new PlayerFilterMapModel
        { Timescale = new TimescaleFilterModel(Rate: 1.25f) });

    public static readonly SoundEffect Slow = new("slow", "slower, with the same voice", new PlayerFilterMapModel
        { Timescale = new TimescaleFilterModel(Speed: 0.7f) });

    public static readonly SoundEffect Fast = new("fast", "faster, with the same voice", new PlayerFilterMapModel
        { Timescale = new TimescaleFilterModel(Speed: 1.5f) });

    public static readonly SoundEffect Deep = new("deep", "a deep voice", new PlayerFilterMapModel
        { Timescale = new TimescaleFilterModel(Pitch: 0.7f) });

    // The lowest four of Lavalink's 15 bands: 25, 40, 63 and 100 Hz.
    public static readonly SoundEffect Bass = new("bass", "a lot of bass", new PlayerFilterMapModel
        { Equalizer = [new EqualizerBandModel(0, 0.4f), new EqualizerBandModel(1, 0.35f), new EqualizerBandModel(2, 0.25f), new EqualizerBandModel(3, 0.1f)] });

    // Lavalink can do 500%, which hurts. 200% is the most that Discord lets people choose for somebody else's volume.
    public static readonly SoundEffect Loud = new("loud", "twice the volume", new PlayerFilterMapModel { Volume = 2f });

    public static readonly ImmutableArray<SoundEffect> All = [Nightcore, Slow, Fast, Deep, Bass, Loud];

    public static SoundEffect? Find(string name) =>
        All.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
}
