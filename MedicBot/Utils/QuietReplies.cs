using DSharpPlus.CommandsNext;
using DSharpPlus.Entities;

namespace MedicBot.Utils;

public static class QuietReplies
{
    /// <summary>For answers that repeat what somebody wrote: nobody gets a ping, whatever the text says.</summary>
    public static Task RespondQuietlyAsync(this CommandContext ctx, string text)
    {
        return ctx.RespondAsync(new DiscordMessageBuilder().WithContent(text).WithAllowedMentions(Mentions.None));
    }
}
