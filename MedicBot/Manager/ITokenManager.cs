namespace MedicBot.Manager;

public interface ITokenManager
{
    TimeSpan AccessTokenLifetime { get; }
    TimeSpan RefreshTokenLifetime { get; }
    string GenerateTemporaryToken(string userId, TimeSpan? duration = null, bool canCreateTokens = true);

    /// <summary>
    ///     A token for share links. It only opens the given audio track, and does not say who shared it.
    /// </summary>
    string GenerateShareToken(string audioId);

    string GenerateRefreshToken();
    string HashToken(string token);
}
