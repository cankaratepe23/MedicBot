namespace MedicBot.Model;

/// <summary>A server that turned intros on.</summary>
public class IntroServer
{
    public const string CollectionName = "introServers";

    /// <summary>The ID of the server.</summary>
    public ulong Id { get; set; }

    public DateTime Since { get; set; }
}
