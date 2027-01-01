using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using MedicBot.Chat;

namespace MedicBot.Commands;

public class DictionaryCommands(DictionaryService dictionary) : BaseCommandModule
{
    [Command("tdk")]
    [Description("Looks up a Turkish word in the TDK dictionary.")]
    public async Task TurkishAsync(CommandContext ctx, [RemainingText] string word = "")
    {
        if (string.IsNullOrWhiteSpace(word))
        {
            await ctx.RespondAsync("Write a Turkish word after the command, like `*tdk kitap`.");
            return;
        }

        await ctx.RespondAsync(await dictionary.FindTurkishAsync(word));
    }

    [Command("define")]
    [Description("Looks up an English word.")]
    public async Task EnglishAsync(CommandContext ctx, [RemainingText] string word = "")
    {
        if (string.IsNullOrWhiteSpace(word))
        {
            await ctx.RespondAsync("Write an English word after the command, like `*define book`.");
            return;
        }

        // As it was typed: the converter lower-cases arguments with Turkish rules, which breaks an English "I".
        await ctx.RespondAsync(await dictionary.FindEnglishAsync(ctx.RawArgumentString));
    }
}
