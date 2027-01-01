using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using DSharpPlus.Entities;
using MedicBot.Repository;
using MedicBot.Utils;
using MedicBot.Voice;
using MongoDB.Driver;
using Serilog;

namespace MedicBot.Commands;

[Group("listen")]
[Description("Voice commands: say \"hey medic\" and the name of a track.")]
public class ListenCommands(IListeningRepository listeningRepository, VoiceTriggerService voiceTrigger) : BaseCommandModule
{
    [GroupCommand]
    public async Task StatusAsync(CommandContext ctx)
    {
        if (!await IsPossibleAsync(ctx))
        {
            return;
        }

        var isOn = listeningRepository.IsServerOn(ctx.Guild.Id);
        var hasAgreed = listeningRepository.HasAgreed(ctx.User.Id);
        await ctx.RespondAsync($"""
                                Voice commands are **{(isOn ? "on" : "off")}** in this server{(voiceTrigger.IsListeningIn(ctx.Guild.Id) ? ", and I am listening now" : "")}.
                                {(hasAgreed ? "I listen to **you**. Stop with `*listen forget`." : "I do **not** listen to you. Start with `*listen me`.")}
                                I only listen to people who asked for it, and only while I am in their voice channel. Nothing you say is stored.
                                """);
    }

    [Command("on")]
    [Description("Turns voice commands on in this server. Needs the permission to manage the server.")]
    public Task OnAsync(CommandContext ctx) => SetServerAsync(ctx, true);

    [Command("off")]
    [Description("Turns voice commands off in this server. Needs the permission to manage the server.")]
    public Task OffAsync(CommandContext ctx) => SetServerAsync(ctx, false);

    [Command("me")]
    [Description("Lets the bot listen to you.")]
    public async Task MeAsync(CommandContext ctx)
    {
        if (!await IsPossibleAsync(ctx))
        {
            return;
        }

        await listeningRepository.SetAgreedAsync(ctx.User.Id, true);
        await ctx.RespondAsync($"""
                                I listen to you from now on while I am in your voice channel. Say "hey medic" and the name of a track.
                                What you say is turned into text to find the track, and then thrown away. Stop with `*listen forget`.
                                {(listeningRepository.IsServerOn(ctx.Guild.Id) ? "" : "Voice commands are still off in this server.")}
                                """);
    }

    // Works always, also where voice commands are not set up.
    [Command("forget")]
    [Aliases("stop")]
    [Description("Stops the bot from listening to you.")]
    public async Task ForgetAsync(CommandContext ctx)
    {
        voiceTrigger.StopExplanations(ctx.User);
        await TurnOffAsync(ctx, () => listeningRepository.SetAgreedAsync(ctx.User.Id, false));
    }

    [Command("explain")]
    [Description("Writes here what I understood when you say a voice command. Use it again to stop.")]
    public async Task ExplainAsync(CommandContext ctx)
    {
        if (await IsPossibleAsync(ctx))
        {
            await ctx.RespondAsync(voiceTrigger.ToggleExplanations(ctx.User, ctx.Channel)
                ? "I will write here what I understood when you say a voice command. Everyone in this channel can read it. Use the command again to stop."
                : "I stopped writing what I understood.");
        }
    }

    private async Task SetServerAsync(CommandContext ctx, bool isOn)
    {
        if (!await IsPossibleAsync(ctx))
        {
            return;
        }

        if (ctx.User.Id != Constants.OwnerId && ctx.Member?.Permissions.HasPermission(DiscordPermission.ManageGuild) != true)
        {
            await ctx.RespondAsync("You need the permission to manage this server.");
            return;
        }

        if (!isOn)
        {
            await TurnOffAsync(ctx, () => listeningRepository.SetServerAsync(ctx.Guild.Id, false));
            return;
        }

        await listeningRepository.SetServerAsync(ctx.Guild.Id, true);
        await ctx.Message.RespondThumbsUpAsync();
    }

    private static async Task TurnOffAsync(CommandContext ctx, Func<Task> turnOff)
    {
        try
        {
            await turnOff();
        }
        catch (Exception e) when (e is MongoException or TimeoutException)
        {
            // It works until the bot restarts, and then the old choice would come back.
            Log.Error(e, "Could not save that listening was turned off");
            await ctx.RespondAsync("I stopped listening, but I could not save it. Please use the command again in a few minutes.");
            return;
        }

        await ctx.Message.RespondThumbsUpAsync();
    }

    private async Task<bool> IsPossibleAsync(CommandContext ctx)
    {
        if (ctx.Guild is null)
        {
            await ctx.RespondAsync("Use this in a server.");
            return false;
        }

        if (!voiceTrigger.IsConfigured)
        {
            await ctx.RespondAsync("Voice commands are not set up.");
            return false;
        }

        return true;
    }
}
