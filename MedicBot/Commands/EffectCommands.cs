using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using MedicBot.Manager;
using MedicBot.Model;

namespace MedicBot.Commands;

public class EffectCommands(IAudioManager audioManager) : BaseCommandModule
{
    [Command("effects")]
    [Description("Lists the sound effects.")]
    public async Task EffectsAsync(CommandContext ctx)
    {
        await ctx.RespondAsync($"""
                                Use an effect instead of `play`, for example `*{SoundEffect.Nightcore.Name} <name>`. Without a name it plays a random track.
                                {string.Join("\n", SoundEffect.All.Select(e => $"`*{e.Name}`: {e.Description}"))}
                                """);
    }

    [Command("nightcore")]
    [Description("Plays a track faster and higher.")]
    public Task NightcoreAsync(CommandContext ctx, [RemainingText] string audioName = "") =>
        AudioCommands.PlayAsync(audioManager, ctx, audioName, SoundEffect.Nightcore);

    [Command("slow")]
    [Description("Plays a track slower.")]
    public Task SlowAsync(CommandContext ctx, [RemainingText] string audioName = "") =>
        AudioCommands.PlayAsync(audioManager, ctx, audioName, SoundEffect.Slow);

    [Command("fast")]
    [Description("Plays a track faster.")]
    public Task FastAsync(CommandContext ctx, [RemainingText] string audioName = "") =>
        AudioCommands.PlayAsync(audioManager, ctx, audioName, SoundEffect.Fast);

    [Command("deep")]
    [Description("Plays a track with a deep voice.")]
    public Task DeepAsync(CommandContext ctx, [RemainingText] string audioName = "") =>
        AudioCommands.PlayAsync(audioManager, ctx, audioName, SoundEffect.Deep);

    [Command("bass")]
    [Description("Plays a track with a lot of bass.")]
    public Task BassAsync(CommandContext ctx, [RemainingText] string audioName = "") =>
        AudioCommands.PlayAsync(audioManager, ctx, audioName, SoundEffect.Bass);

    [Command("loud")]
    [Description("Plays a track with twice the volume.")]
    public Task LoudAsync(CommandContext ctx, [RemainingText] string audioName = "") =>
        AudioCommands.PlayAsync(audioManager, ctx, audioName, SoundEffect.Loud);
}
