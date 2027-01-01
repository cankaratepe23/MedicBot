namespace MedicBot.Model;

/// <summary>IDs are text, because JavaScript rounds large numbers. The owner is the one who runs the bot.</summary>
public sealed record ProfileDto(string Id, string Name, string? AvatarUrl, bool CanAdd, bool IsOwner, IReadOnlyList<ProfileGuildDto> Guilds);

public sealed record ProfileGuildDto(string Id, string Name, string? IconUrl, bool IsInVoice);
