using System.Globalization;
using System.Text;
using System.Text.Json;
using DSharpPlus.Entities;
using MedicBot.Options;
using Microsoft.Extensions.Options;

namespace MedicBot.Chat;

/// <summary>Looks up words in a Turkish (TDK) and an English dictionary.</summary>
public class DictionaryService(ChatWebClient web, IOptions<ChatOptions> options)
{
    private const int MaxWordLength = 100;
    private const int MaxMeanings = 5;
    private const string NotFound = "I found no meaning for this.";
    private const string Unavailable = "The dictionary does not answer right now. Please try again later.";

    public async Task<DiscordMessageBuilder> FindTurkishAsync(string word)
    {
        word = word.Trim().ToLower(CultureInfo.GetCultureInfo("tr-TR"));
        if (word.Length > MaxWordLength)
        {
            return Answer(NotFound);
        }

        if (await web.GetAsync(options.Value.TurkishDictionaryUrl, $"gts?ara={Uri.EscapeDataString(word)}") is not { } found)
        {
            return Answer(Unavailable);
        }

        if (found.Get("error").Text() is not null)
        {
            return Answer(NotFound);
        }

        // Words that are only written the same ("yüz") are separate entries.
        var entries = found.Items().ToArray();
        var meanings = entries.SelectMany(e => e.Get("anlamlarListe").Items()).Where(m => m.Get("anlam").Text() is not null).Take(MaxMeanings).ToArray();
        if (meanings.Length == 0)
        {
            return Answer(Unavailable);
        }

        var text = new StringBuilder();
        var origins = entries.Select(e => e.Get("lisan").Text()).OfType<string>().Distinct().ToArray();
        if (origins.Length > 0)
        {
            text.Append("Origin: ").Append(string.Join(", ", origins).Shorten(200)).Append("\n\n");
        }

        for (var i = 0; i < meanings.Length; i++)
        {
            var kinds = string.Join(", ", meanings[i].Get("ozelliklerListe").Items().Select(k => k.Get("tam_adi").Text()).OfType<string>());
            text.Append(i + 1).Append(". ").Append(kinds.Length == 0 ? "" : $"*{kinds.Shorten(60)}* ")
                .Append(meanings[i].Get("anlam").Text()!.Shorten(300)).Append('\n');
            var example = meanings[i].Get("orneklerListe").Items().FirstOrDefault(e => e.Get("ornek").Text() is not null);
            if (example.Get("ornek").Text() is { } sentence)
            {
                var author = example.Get("yazar").Items().FirstOrDefault().Get("tam_adi").Text();
                text.Append("> ").Append(sentence.Shorten(300)).Append(author is null ? "" : $" ({author.Shorten(60)})").Append('\n');
            }
        }

        return Answer(new DiscordEmbedBuilder().WithTitle(Title(entries[0].Get("madde"), word)).WithDescription(text.ToString()));
    }

    public async Task<DiscordMessageBuilder> FindEnglishAsync(string word)
    {
        word = word.Trim().ToLowerInvariant();
        if (word.Length > MaxWordLength)
        {
            return Answer(NotFound);
        }

        if (await web.GetAsync(options.Value.EnglishDictionaryUrl, $"api/v2/entries/en/{Uri.EscapeDataString(word)}") is not { } found)
        {
            return Answer(Unavailable);
        }

        if (found.Get("title").Text() is not null)
        {
            return Answer(NotFound);
        }

        var entries = found.Items().ToArray();
        // Different origins are separate entries, so the same part of speech can come more than once.
        var parts = entries.SelectMany(e => e.Get("meanings").Items())
            .GroupBy(m => m.Get("partOfSpeech").Text() ?? "other",
                m => m.Get("definitions").Items().Where(d => d.Get("definition").Text() is not null))
            .Select(g => (Name: g.Key, Definitions: g.SelectMany(d => d).Take(3).ToArray()))
            .Where(p => p.Definitions.Length > 0).Take(MaxMeanings).ToArray();
        if (parts.Length == 0)
        {
            return Answer(Unavailable);
        }

        var embed = new DiscordEmbedBuilder().WithTitle(Title(entries[0].Get("word"), word));
        var phonetic = entries.SelectMany(e => e.Get("phonetics").Items().Select(p => p.Get("text")).Prepend(e.Get("phonetic")))
            .Select(p => p.Text()).FirstOrDefault(p => p is not null);
        if (phonetic is not null)
        {
            embed.WithDescription(phonetic.Shorten(200));
        }

        foreach (var (name, definitions) in parts)
        {
            // At most 3 * 325 characters, and a field can have 1024.
            var lines = definitions.Select((d, i) => $"{i + 1}. {d.Get("definition").Text()!.Shorten(200)}" +
                                                     (d.Get("example").Text() is { } example ? $"\n> {example.Shorten(110)}" : ""));
            embed.AddField(name.Shorten(100), string.Join('\n', lines));
        }

        return Answer(embed);
    }

    private static string Title(JsonElement fromService, string typed) => (fromService.Text() ?? typed).Shorten(200);

    private static DiscordMessageBuilder Answer(string text) => new DiscordMessageBuilder().WithContent(text).WithAllowedMentions(Mentions.None);

    private static DiscordMessageBuilder Answer(DiscordEmbedBuilder embed) => new DiscordMessageBuilder().AddEmbed(embed).WithAllowedMentions(Mentions.None);
}
