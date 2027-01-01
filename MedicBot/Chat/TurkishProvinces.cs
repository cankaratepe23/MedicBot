using System.Globalization;
using System.Text;

namespace MedicBot.Chat;

/// <summary>Finds the name of a Turkish province in a message, also with an ending: "ankara'da", "izmirde".</summary>
internal static class TurkishProvinces
{
    public const string Default = "İstanbul";

    private static readonly string[] Names =
    [
        "Adana", "Adıyaman", "Afyonkarahisar", "Ağrı", "Aksaray", "Amasya", "Ankara", "Antalya", "Ardahan", "Artvin", "Aydın", "Balıkesir",
        "Bartın", "Batman", "Bayburt", "Bilecik", "Bingöl", "Bitlis", "Bolu", "Burdur", "Bursa", "Çanakkale", "Çankırı", "Çorum", "Denizli",
        "Diyarbakır", "Düzce", "Edirne", "Elazığ", "Erzincan", "Erzurum", "Eskişehir", "Gaziantep", "Giresun", "Gümüşhane", "Hakkari",
        "Hatay", "Iğdır", "Isparta", "İstanbul", "İzmir", "Kahramanmaraş", "Karabük", "Karaman", "Kars", "Kastamonu", "Kayseri", "Kilis",
        "Kırıkkale", "Kırklareli", "Kırşehir", "Kocaeli", "Konya", "Kütahya", "Malatya", "Manisa", "Mardin", "Mersin", "Muğla", "Muş",
        "Nevşehir", "Niğde", "Ordu", "Osmaniye", "Rize", "Sakarya", "Samsun", "Siirt", "Sinop", "Sivas", "Şanlıurfa", "Şırnak", "Tekirdağ",
        "Tokat", "Trabzon", "Tunceli", "Uşak", "Van", "Yalova", "Yozgat", "Zonguldak"
    ];

    private static readonly Dictionary<string, string> Provinces = new(
        Names.Select(n => KeyValuePair.Create(Fold(n), n)).Concat(
        [
            KeyValuePair.Create("afyon", "Afyonkarahisar"), KeyValuePair.Create("antep", "Gaziantep"), KeyValuePair.Create("urfa", "Şanlıurfa"),
            KeyValuePair.Create("maras", "Kahramanmaraş"), KeyValuePair.Create("izmit", "Kocaeli"), KeyValuePair.Create("adapazari", "Sakarya"),
            KeyValuePair.Create("antakya", "Hatay"), KeyValuePair.Create("icel", "Mersin")
        ]));

    private static readonly string[] Endings =
        ["da", "de", "ta", "te", "daki", "deki", "taki", "teki", "dan", "den", "tan", "ten", "ya", "ye", "nin", "nun"];

    // Only for longer names: "musa" and "musun" are not Muş, and "karşı" is not Kars.
    private static readonly string[] ShortEndings = ["a", "e", "in", "un"];

    /// <summary>Turkish lowercase without the Turkish letters, so that "İFTARA" and "iftara", "kaldı" and "kaldi" are equal.</summary>
    public static string Fold(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text.ToLower(CultureInfo.GetCultureInfo("tr-TR")).Normalize(NormalizationForm.FormD))
        {
            if (char.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                result.Append(c == 'ı' ? 'i' : c);
            }
        }

        return result.ToString();
    }

    /// <param name="word">A folded word, which can have an apostrophe in it.</param>
    public static string? Find(string word)
    {
        var apostrophe = word.IndexOf('\'');
        if (apostrophe >= 0)
        {
            return Provinces.GetValueOrDefault(word[..apostrophe]);
        }

        if (Provinces.TryGetValue(word, out var exact))
        {
            return exact;
        }

        foreach (var (name, province) in Provinces)
        {
            if (word.StartsWith(name, StringComparison.Ordinal) &&
                (Endings.Contains(word[name.Length..]) || (name.Length > 4 && ShortEndings.Contains(word[name.Length..]))))
            {
                return province;
            }
        }

        return null;
    }
}
