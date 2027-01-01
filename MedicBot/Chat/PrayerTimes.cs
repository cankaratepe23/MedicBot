using System.Globalization;
using MedicBot.Options;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace MedicBot.Chat;

/// <summary>When fasting starts (İmsak) and ends (the evening call) on one day.</summary>
public sealed record FastingTimes(TimeOnly Imsak, TimeOnly Evening);

/// <summary>The times of Diyanet, calculated by Aladhan.</summary>
public sealed class PrayerTimes(ChatWebClient web, IOptions<ChatOptions> options) : IDisposable
{
    // Today and tomorrow for all 81 provinces fit.
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 200 });

    /// <summary>Returns null if the service gives no useful answer.</summary>
    public async Task<FastingTimes?> GetAsync(string province, DateOnly date)
    {
        if (_cache.TryGetValue((province, date), out FastingTimes? cached))
        {
            return cached;
        }

        // Method 13 is Diyanet.
        var path = $"v1/timingsByCity/{date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)}?city={Uri.EscapeDataString(province)}&country=Turkey&method=13";
        var timings = (await web.GetAsync(options.Value.PrayerTimesUrl, path))?.Get("data").Get("timings") ?? default;
        // Diyanet's İmsak is what Aladhan calls Fajr. Aladhan's own "Imsak" is ten minutes earlier.
        if (Time(timings.Get("Fajr").Text()) is not { } imsak || Time(timings.Get("Maghrib").Text()) is not { } evening)
        {
            return null;
        }

        var times = new FastingTimes(imsak, evening);
        _cache.Set((province, date), times, new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(2) });
        return times;
    }

    // Some answers have the time zone behind the time: "18:36 (+03)".
    private static TimeOnly? Time(string? text)
    {
        return TimeOnly.TryParseExact(text?.Split(' ')[0], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;
    }

    public void Dispose() => _cache.Dispose();
}
