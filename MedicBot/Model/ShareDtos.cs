namespace MedicBot.Model;

public sealed record ShareLinkDto(string Code, string Url);

public sealed record ShareDto(string Code, string Url, string TrackId, string TrackName, DateTime CreatedAt);
