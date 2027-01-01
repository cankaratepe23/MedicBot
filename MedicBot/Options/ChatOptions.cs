namespace MedicBot.Options;

/// <summary>The web services behind the dictionary commands and the iftar answers.</summary>
public class ChatOptions
{
    public const string SectionName = "Chat";

    public string TurkishDictionaryUrl { get; set; } = "https://sozluk.gov.tr";
    public string EnglishDictionaryUrl { get; set; } = "https://api.dictionaryapi.dev";
    public string PrayerTimesUrl { get; set; } = "https://api.aladhan.com";
}
