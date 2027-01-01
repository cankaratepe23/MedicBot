using DSharpPlus.Entities;
using MedicBot.Repository;

namespace MedicBot.Chat;

/// <summary>Answers ordinary messages that ask how long it is until iftar or sahur.</summary>
public class IftarService(IChatSettingsRepository settings, PrayerTimes prayerTimes, TimeProvider timeProvider)
{
    private const string Unavailable = "Ezan vakitlerine şu an ulaşamıyorum, biraz sonra tekrar sor.";
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    private readonly Cooldown<ulong> _channels = new(TimeSpan.FromSeconds(5), timeProvider);

    public async Task<bool> IsOnAsync(ulong guildId) => !(await settings.GetAsync(guildId)).IsIftarOff;

    public Task SetOnAsync(ulong guildId, bool isOn) => settings.ChangeAsync(guildId, s => s with { IsIftarOff = !isOn });

    /// <param name="guildId">Null in direct messages, which have no switch.</param>
    /// <returns>False if the message is not a question about iftar or sahur.</returns>
    public async Task<bool> HandleAsync(DiscordMessage message, ulong? guildId)
    {
        if (IftarQuestion.Parse(message.Content) is not { } question)
        {
            return false;
        }

        // On is the default, also while the database does not answer.
        var isOff = guildId is not null && await settings.GetIfKnownAsync(guildId.Value) is { IsIftarOff: true };
        if (!isOff && _channels.TryUse(message.ChannelId))
        {
            var answer = await AnswerAsync(question) ?? Unavailable;
            await message.RespondQuietlyAsync(question.Province is null ? answer : $"{question.Province}: {answer}");
        }

        return true;
    }

    private async Task<string?> AnswerAsync(IftarQuestion question)
    {
        var now = TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), Istanbul).DateTime;
        // Whole minutes, so that the answer fits to what the clock shows.
        now = now.Date.AddMinutes((int)now.TimeOfDay.TotalMinutes);
        var province = question.Province ?? TurkishProvinces.Default;

        if (question.IsSahur)
        {
            return await NextAsync(province, now, t => t.Imsak) is { } next ? $"İmsak {next:HH:mm} saatinde, yani {Until(now, next)} kaldı." : null;
        }

        if (!question.AsksHowLong)
        {
            if (await prayerTimes.GetAsync(province, DateOnly.FromDateTime(now)) is not { } today)
            {
                return null;
            }

            if (now.TimeOfDay >= today.Evening.ToTimeSpan())
            {
                return await NextAsync(province, now, t => t.Imsak) is { } sahur ? $"Okundu! Sahura {Until(now, sahur)} kaldı." : "Okundu!";
            }
        }

        return await NextAsync(province, now, t => t.Evening) is { } iftar
            ? $"Akşam ezanı {iftar:HH:mm} saatinde okunuyor, yani {Until(now, iftar)} kaldı."
            : null;
    }

    private async Task<DateTime?> NextAsync(string province, DateTime now, Func<FastingTimes, TimeOnly> time)
    {
        foreach (var date in new[] { DateOnly.FromDateTime(now), DateOnly.FromDateTime(now).AddDays(1) })
        {
            if (await prayerTimes.GetAsync(province, date) is not { } times)
            {
                return null;
            }

            if (date.ToDateTime(time(times)) is var next && next > now)
            {
                return next;
            }
        }

        return null;
    }

    private static string Until(DateTime now, DateTime next)
    {
        var minutes = (int)(next - now).TotalMinutes;
        return (minutes / 60, minutes % 60) switch
        {
            (0, var m) => $"{m} dakika",
            (var h, 0) => $"{h} saat",
            var (h, m) => $"{h} saat {m} dakika"
        };
    }
}
