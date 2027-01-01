using DSharpPlus;
using DSharpPlus.Entities;
using MedicBot.Model;
using MedicBot.Utils;

namespace MedicBot.Manager;

public class ProfileManager : IProfileManager
{
    private readonly DiscordClient _client;
    private readonly IAudioManager _audioManager;

    public ProfileManager(DiscordClient client, IAudioManager audioManager)
    {
        _client = client;
        _audioManager = audioManager;
    }

    public async Task<ProfileDto> GetAsync(ulong userId)
    {
        var guilds = _client.Guilds.Values.Where(g => g.Members.ContainsKey(userId)).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        DiscordUser? user = guilds.Select(g => g.Members.GetValueOrDefault(userId)).FirstOrDefault(m => m is not null);
        user ??= await _client.GetUserAsync(userId);
        return new ProfileDto(userId.ToString(), user.GlobalName ?? user.Username, user.AvatarUrl, _audioManager.CanAdd(userId), userId == Constants.OwnerId,
            guilds.ConvertAll(g => new ProfileGuildDto(g.Id.ToString(), g.Name, g.IconUrl,
                g.VoiceStates.GetValueOrDefault(userId)?.ChannelId is not null)));
    }
}
