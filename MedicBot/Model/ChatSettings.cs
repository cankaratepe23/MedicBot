namespace MedicBot.Model;

/// <summary>What a server chose for ordinary messages. Never changed in place, because many messages read it at once.</summary>
public record ChatSettings
{
    public const string CollectionName = "chatSettings";

    /// <summary>The ID of the server.</summary>
    public ulong Id { get; init; }

    public bool IsIftarOff { get; init; }
    public ChatTrigger[] Triggers { get; init; } = [];
}

/// <summary>The bot answers a message that contains the phrase with one of the replies.</summary>
public record ChatTrigger
{
    public string Phrase { get; init; } = "";
    public string[] Replies { get; init; } = [];
}
