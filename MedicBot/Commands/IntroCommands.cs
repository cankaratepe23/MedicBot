using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using DSharpPlus.Entities;
using MedicBot.Manager;
using MedicBot.Model;
using MedicBot.Repository;
using MedicBot.Utils;
using Serilog;

namespace MedicBot.Commands;

public class IntroCommands(IIntroRepository introRepository, IAudioRepository audioRepository, IAudioManager audioManager) : BaseCommandModule
{
    private static readonly TimeSpan LongestIntro = TimeSpan.FromSeconds(15);

    [Command("intro")]
    [Description("Your intro is a track that plays when you join voice. `*intro <name>` sets it, `*intro` shows it, `*intro off` removes it.")]
    public async Task IntroAsync(CommandContext ctx, [RemainingText] string name = "")
    {
        if (ctx.Guild is null)
        {
            await ctx.RespondAsync("Use this in a server.");
            return;
        }

        try
        {
            switch (name?.Trim())
            {
                case null or "":
                    await ShowAsync(ctx);
                    break;
                case "off":
                    await introRepository.RemoveTrackAsync(ctx.User.Id);
                    await ctx.Message.RespondThumbsUpAsync();
                    break;
                case var trackName:
                    await SetAsync(ctx, trackName);
                    break;
            }
        }
        catch (Exception e)
        {
            Log.Error(e, "The intro command of {User} failed", ctx.User);
            await ctx.RespondAsync("That did not work. Please try again later.");
        }
    }

    [Command("intros")]
    [Description("Turns intros on or off in this server: `*intros on`, `*intros off`. Needs the permission to manage the server.")]
    public async Task IntrosAsync(CommandContext ctx, string onOrOff = "")
    {
        if (ctx.Guild is null)
        {
            await ctx.RespondAsync("Use this in a server.");
            return;
        }

        if (onOrOff is not ("on" or "off"))
        {
            await ctx.RespondAsync($"Intros are **{(await introRepository.IsServerOnAsync(ctx.Guild.Id) ? "on" : "off")}** in this server. " +
                                   "Change it with `*intros on` or `*intros off`, and choose yours with `*intro <name>`.");
            return;
        }

        if (ctx.User.Id != Constants.OwnerId && ctx.Member?.Permissions.HasPermission(DiscordPermission.ManageGuild) != true)
        {
            await ctx.RespondAsync("You need the permission to manage this server.");
            return;
        }

        await introRepository.SetServerAsync(ctx.Guild.Id, onOrOff == "on");
        await ctx.Message.RespondThumbsUpAsync();
    }

    private async Task ShowAsync(CommandContext ctx)
    {
        if (await introRepository.GetTrackIdAsync(ctx.User.Id) is not { } trackId)
        {
            await ctx.RespondAsync("You have no intro. Choose one with `*intro <name>`.");
            return;
        }

        var track = audioRepository.FindById(trackId);
        await ctx.RespondQuietlyAsync(track switch
        {
            null => "The track of your intro was deleted. Choose another one with `*intro <name>`.",
            // Its name must not be shown here either.
            _ when !track.IsAllowedIn(ctx.Guild) => "Your intro can't be played in this server.",
            _ => $"Your intro is {Quote(track)}. Remove it with `*intro off`.{await HintAsync(ctx)}"
        });
    }

    private async Task SetAsync(CommandContext ctx, string name)
    {
        var track = (await audioManager.FindAsync(name, 1, ctx.Guild)).FirstOrDefault();
        if (track is null)
        {
            await ctx.RespondAsync("No track was found with this name.");
            return;
        }

        if (!File.Exists(track.Path))
        {
            await ctx.RespondQuietlyAsync($"The file of {Quote(track)} does not exist.");
            return;
        }

        var length = await audioManager.GetLengthAsync(track);
        if (length > LongestIntro)
        {
            await ctx.RespondQuietlyAsync($"{Quote(track)} is too long for an intro. The limit is {LongestIntro.TotalSeconds} seconds.");
            return;
        }

        await introRepository.SetTrackAsync(ctx.User.Id, track.Id.ToString());
        await ctx.RespondQuietlyAsync($"Your intro is now {Quote(track)}.{await HintAsync(ctx)}");
    }

    private async Task<string> HintAsync(CommandContext ctx) =>
        await introRepository.IsServerOnAsync(ctx.Guild.Id) ? "" : " Intros are still off in this server.";

    private static string Quote(AudioTrack track) => $"`{track.Name.Replace('`', '\'')}`";
}
