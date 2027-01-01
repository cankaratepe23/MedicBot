using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MedicBot.Model;

/// <summary>A public link to one track. Works until the person removes it or the track is deleted.</summary>
public class Share
{
    public const string CollectionName = "shares";

    // As the ID, so that the database itself refuses a code that is already in use.
    [BsonId]
    public string Code { get; set; } = null!;

    public ObjectId TrackId { get; set; }
    public ulong UserId { get; set; }
    public DateTime CreatedAt { get; set; }
}
