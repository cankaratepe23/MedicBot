using System.Text.Json;
using DSharpPlus.CommandsNext;
using DSharpPlus.Entities;
using MedicBot.Utils;
using MongoDB.Driver;
using Serilog;

namespace MedicBot.Chat;

internal static class ChatExtensions
{
    /// <summary>Answers with text from a person or the internet, which must not be able to ping anyone.</summary>
    public static Task RespondQuietlyAsync(this DiscordMessage message, string text)
    {
        return message.RespondAsync(new DiscordMessageBuilder().WithContent(text).WithAllowedMentions(Mentions.None));
    }

    /// <summary>Runs a command that changes something for the whole server, if the person may do that.</summary>
    public static async Task ManageServerAsync(this CommandContext ctx, Func<Task> command)
    {
        if (ctx.Guild is null)
        {
            await ctx.RespondAsync("Use this in a server.");
            return;
        }

        if (ctx.User.Id != Constants.OwnerId && ctx.Member?.Permissions.HasPermission(DiscordPermission.ManageGuild) != true)
        {
            await ctx.RespondAsync("You need the permission to manage this server.");
            return;
        }

        try
        {
            await command();
        }
        catch (ArgumentException e)
        {
            await ctx.Message.RespondQuietlyAsync(e.Message);
        }
        catch (Exception e) when (e is MongoException or TimeoutException)
        {
            Log.Error(e, "The chat settings of a server could not be read or saved");
            await ctx.RespondAsync("The database does not answer right now. Please try again in a few minutes.");
        }
    }

    /// <summary>Makes a text fit into a message, on one line.</summary>
    public static string Shorten(this string text, int maxLength)
    {
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length <= maxLength)
        {
            return text;
        }

        // Never cut an emoji in half.
        var end = maxLength - 1;
        return text[..(char.IsHighSurrogate(text[end - 1]) ? end - 1 : end)] + "…";
    }

    #region Reading answers from the internet, where anything can be missing or different

    public static JsonElement Get(this JsonElement element, string name)
    {
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;
    }

    public static IEnumerable<JsonElement> Items(this JsonElement element)
    {
        return element.ValueKind == JsonValueKind.Array ? element.EnumerateArray() : [];
    }

    /// <summary>The text, or null if there is none.</summary>
    public static string? Text(this JsonElement element)
    {
        var text = element.ValueKind == JsonValueKind.String ? element.GetString() : null;
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    #endregion
}
