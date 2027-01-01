namespace MedicBot.Model;

/// <summary>IDs are text, because JavaScript rounds large numbers.</summary>
public sealed record ProfileDto(string Id, string Name, string? AvatarUrl, bool CanAdd, IReadOnlyList<ProfileGuildDto> Guilds);

public sealed record ProfileGuildDto(string Id, string Name, string? IconUrl, bool IsInVoice);
