using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using MedicBot.Chat;
using MedicBot.Utils;

namespace MedicBot.Commands;

public class IftarCommands(IftarService iftar) : BaseCommandModule
{
    [Command("iftar")]
    [Description("Turns the answers to iftar and sahur questions on or off in this server. Needs the permission to manage the server.")]
    public async Task SwitchAsync(CommandContext ctx, [RemainingText] string choice = "")
    {
        // "@MedicBot iftar kaçta" comes here because of its first word, but everybody may ask that.
        if (!await iftar.HandleAsync(ctx.Message, ctx.Guild?.Id))
        {
            await ctx.ManageServerAsync(() => SwitchAsync(ctx.Guild!.Id, choice, ctx));
        }
    }

    private async Task SwitchAsync(ulong guildId, string choice, CommandContext ctx)
    {
        if (choice?.Trim() is not ("on" or "off"))
        {
            await ctx.RespondAsync($"Answers to iftar and sahur questions are **{(await iftar.IsOnAsync(guildId) ? "on" : "off")}**. Change it with `*iftar on` or `*iftar off`.");
            return;
        }

        await iftar.SetOnAsync(guildId, choice.Trim() == "on");
        await ctx.Message.RespondThumbsUpAsync();
    }
}
