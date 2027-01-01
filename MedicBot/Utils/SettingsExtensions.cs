using MedicBot.Repository;

namespace MedicBot.Utils;

public static class SettingsExtensions
{
    /// <summary>A number from the settings, or the default if nobody has set it.</summary>
    public static int GetNumber(this ISettingsRepository settings, string key, int defaultValue)
    {
        return settings.Get(key, true)?.Value is { } value ? Convert.ToInt32(value) : defaultValue;
    }
}
