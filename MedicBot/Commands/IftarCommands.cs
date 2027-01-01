using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using MedicBot.Chat;
using MedicBot.Utils;

namespace MedicBot.Commands;

public class IftarCommands(IftarService iftar) : BaseCommandModule
{
    [Command("iftar")]
    [Description("Turns the answers to iftar and sahur questions on or off in this server. Needs the permission to manage the server.")]
    public Task SwitchAsync(CommandContext ctx, [RemainingText] string choice = "") => ctx.ManageServerAsync(async () =>
    {
        if (choice?.Trim() is not ("on" or "off"))
        {
            await ctx.RespondAsync($"Answers to iftar and sahur questions are **{(await iftar.IsOnAsync(ctx.Guild.Id) ? "on" : "off")}**. Change it with `*iftar on` or `*iftar off`.");
            return;
        }

        await iftar.SetOnAsync(ctx.Guild.Id, choice.Trim() == "on");
        await ctx.Message.RespondThumbsUpAsync();
    });
}
