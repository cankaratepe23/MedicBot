using DSharpPlus;
using DSharpPlus.CommandsNext;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using MedicBot.Chat;
using MedicBot.Utils;
using Serilog;

namespace MedicBot.EventHandler;

/// <summary>Passes ordinary messages, written by people and not commands, to the features that answer them.</summary>
public sealed class ChatMessageHandler(CommandsNextExtension commands, TriggerService triggers, IftarService iftar)
    : IEventHandler<MessageCreatedEventArgs>
{
    public Task HandleEventAsync(DiscordClient sender, MessageCreatedEventArgs eventArgs)
    {
        if (!IsOrdinary(sender, eventArgs.Message))
        {
            return Task.CompletedTask;
        }

        // Not awaited, and on other threads: commands come through the same event and must not wait for this.
        Run(() => iftar.HandleAsync(eventArgs.Message, eventArgs.Guild?.Id));
        if (eventArgs.Guild is { } guild && eventArgs.Author is DiscordMember member)
        {
            Run(() => triggers.HandleAsync(eventArgs.Message, guild, member));
        }

        return Task.CompletedTask;
    }

    private bool IsOrdinary(DiscordClient client, DiscordMessage message)
    {
        if (message.Author is null or { IsBot: true } || message.MessageType is not (DiscordMessageType.Default or DiscordMessageType.Reply) ||
            string.IsNullOrWhiteSpace(message.Content) || Constants.BotPrefixes.Any(p => message.Content.StartsWith(p, StringComparison.Ordinal)))
        {
            return false;
        }

        // Commands can start with a mention of the bot too. Questions after a mention are ordinary messages.
        var mention = message.GetMentionPrefixLength(client.CurrentUser);
        return mention < 0 || commands.FindCommand(message.Content[mention..].Trim(), out _) is null;
    }

    private static void Run(Func<Task> answer) => _ = Task.Run(async () =>
    {
        try
        {
            await answer();
        }
        catch (Exception e)
        {
            Log.Warning(e, "An ordinary message could not be answered");
        }
    });
}
