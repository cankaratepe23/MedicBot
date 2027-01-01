using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using MedicBot.Chat;
using MedicBot.Utils;

namespace MedicBot.Commands;

[Group("trigger")]
[Aliases("triggers")]
[Description("Answers to phrases in ordinary messages. Needs the permission to manage the server.")]
public class TriggerCommands(TriggerService triggers) : BaseCommandModule
{
    private const string Usage = "Use `*trigger add <phrase> | <reply>`, `*trigger list` or `*trigger remove <phrase>`. The reply `play: <track>` plays a track.";

    [GroupCommand]
    public Task HelpAsync(CommandContext ctx, [RemainingText] string text = "") => ctx.ManageServerAsync(() => ctx.RespondAsync(Usage));

    [Command("add")]
    [Description("Adds a reply to a phrase: `*trigger add good night | sleep well`. The reply `play: <track>` plays a track.")]
    public Task AddAsync(CommandContext ctx, [RemainingText] string text = "") => ctx.ManageServerAsync(async () =>
    {
        // As it was typed: the converter lower-cases arguments.
        if (ctx.RawArgumentString?.Split('|', 2) is not [var phrase, var reply])
        {
            await ctx.RespondAsync(Usage);
            return;
        }

        await triggers.AddAsync(ctx.Guild.Id, phrase, reply);
        await ctx.Message.RespondThumbsUpAsync();
    });

    [Command("remove")]
    [Aliases("delete")]
    [Description("Removes a phrase with all its replies.")]
    public Task RemoveAsync(CommandContext ctx, [RemainingText] string phrase = "") => ctx.ManageServerAsync(async () =>
    {
        await triggers.RemoveAsync(ctx.Guild.Id, ctx.RawArgumentString ?? "");
        await ctx.Message.RespondThumbsUpAsync();
    });

    [Command("list")]
    [Description("Shows all phrases and their replies.")]
    public Task ListAsync(CommandContext ctx) => ctx.ManageServerAsync(async () =>
    {
        var all = await triggers.ListAsync(ctx.Guild.Id);
        if (all.Length == 0)
        {
            await ctx.RespondAsync("There are no triggers in this server.");
            return;
        }

        // 50 long phrases do not fit into one message.
        var lines = all.Select(t => $"`{t.Phrase.Replace('`', '\'')}`: {string.Join(" / ", t.Replies).Shorten(60)}{(t.Replies.Length > 1 ? $" ({t.Replies.Length} replies)" : "")}");
        foreach (var part in lines.Chunk(10))
        {
            await ctx.Message.RespondQuietlyAsync(string.Join('\n', part));
        }
    });
}
