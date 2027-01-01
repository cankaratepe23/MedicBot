namespace MedicBot.Model;

/// <summary>A server that turned the voice trigger on, or a person who agreed to be listened to.</summary>
public class ListeningConsent
{
    public const string CollectionName = "listeningConsents";

    /// <summary>The ID of the server or the person.</summary>
    public ulong Id { get; set; }

    public bool IsServer { get; set; }
    public DateTime Since { get; set; }
}
