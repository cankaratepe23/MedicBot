using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MedicBot.Chat;

/// <summary>Finds the name of a Turkish province in a message, also with an ending: "ankara'da", "izmirde".</summary>
internal static partial class TurkishProvinces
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

    // Other words begin like these: "musa" and "musun" are not Muş, "karşı" and "karşın" are not Kars, and "içeli" is not İçel.
    private static readonly string[] NoShortEndings = ["mus", "kars", "icel"];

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
                (Ending().IsMatch(word[name.Length..]) || (!NoShortEndings.Contains(name) && ShortEnding().IsMatch(word[name.Length..]))))
            {
                return province;
            }
        }

        return null;
    }

    // "-dayım", "-dakiler" and "-dan", then "-lıyız" and "-lılar", then "-ya", "-yı" and "-nın". No plain "-lar": "uşaklar" are children.
    [GeneratedRegex("""
        ^(
            [dt][ae] ( n | ki(l[ae]r([ae]|in)?)? | yi[mz] | y[dm]i[mksz]? | yken | sin(iz)? | l[ae]r )?
          | l[iu] ( y[iu][mz] | s[iu]n([iu]z)? | l[ae]r([ae]|[iu]n|[iu]z)? | n[iu]n | y[ae] )?
          | y[aeiu] | n[iu]n
        )$
        """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Ending();

    [GeneratedRegex("^([aeiu]|[iu]n)$")]
    private static partial Regex ShortEnding();
}
