using MongoDB.Bson;

namespace MedicBot.Model;

/// <summary>The track that plays when a person joins voice.</summary>
public class UserIntro
{
    public const string CollectionName = "userIntros";

    /// <summary>The ID of the person.</summary>
    public ulong Id { get; set; }

    public ObjectId TrackId { get; set; }
}
