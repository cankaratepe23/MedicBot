using System.Globalization;
using System.Text;

namespace MedicBot.Voice.Matching;

/// <summary>
///     Brings track names and recognized speech into the same form, so that "Zurna 2", "zurna iki" and "ZURNA İKİ" are equal.
/// </summary>
public static class SpokenText
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private static readonly string[] Ones = ["", "bir", "iki", "üç", "dört", "beş", "altı", "yedi", "sekiz", "dokuz"];
    private static readonly string[] Tens = ["", "on", "yirmi", "otuz", "kırk", "elli", "altmış", "yetmiş", "seksen", "doksan"];

    /// <summary>The words of a text: Turkish lowercase, without punctuation, and with numbers written out.</summary>
    public static string[] Words(string text)
    {
        var result = new StringBuilder(text.Length + 16);
        var lower = text.Normalize(NormalizationForm.FormC).ToLower(Turkish);
        for (var i = 0; i < lower.Length; i++)
        {
            var c = lower[i];
            if (char.IsAsciiDigit(c))
            {
                var end = i;
                while (end < lower.Length && char.IsAsciiDigit(lower[end]))
                {
                    end++;
                }

                result.Append(' ').Append(Number(lower[i..end])).Append(' ');
                i = end - 1;
            }
            else if (char.IsLetter(c))
            {
                result.Append(c switch { 'â' => 'a', 'î' => 'i', 'û' => 'u', _ => c });
            }
            else if (c is not ('\'' or '’' or '`') && char.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                // An apostrophe does not split a word: "Ankara'nın" is heard as "ankaranın".
                result.Append(' ');
            }
        }

        return result.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    ///     How a word sounds, roughly: letters that recognizers and people mix up become the same. Words are joined when they
    ///     are compared, because recognizers often split them in the wrong place.
    /// </summary>
    public static string Key(string word)
    {
        var key = new StringBuilder(word.Length + 2);
        foreach (var c in word)
        {
            switch (c)
            {
                case 'ç': key.Append('c'); break;
                case 'ğ': break;
                case 'ı': key.Append('i'); break;
                case 'ö': key.Append('o'); break;
                case 'ş': key.Append('s'); break;
                case 'ü': key.Append('u'); break;
                case 'q': key.Append('k'); break;
                case 'w': key.Append('v'); break;
                case 'x': key.Append("ks"); break;
                default: key.Append(c); break;
            }
        }

        return key.ToString();
    }

    public static string Key(IEnumerable<string> words) => string.Concat(words.Select(Key));

    private static string Number(string digits)
    {
        // Long numbers and numbers with a leading zero are read digit by digit.
        if (digits.Length > 6 || (digits.Length > 1 && digits[0] == '0'))
        {
            return string.Join(' ', digits.Select(d => Number(d.ToString())));
        }

        var value = int.Parse(digits, CultureInfo.InvariantCulture);
        return value == 0 ? "sıfır" : string.Join(' ', Parts(value));
    }

    private static IEnumerable<string> Parts(int value)
    {
        if (value >= 1000)
        {
            // "bin", not "bir bin".
            foreach (var part in value / 1000 == 1 ? [] : Parts(value / 1000))
            {
                yield return part;
            }

            yield return "bin";
            value %= 1000;
        }

        if (value >= 100)
        {
            if (value / 100 > 1)
            {
                yield return Ones[value / 100];
            }

            yield return "yüz";
            value %= 100;
        }

        if (value >= 10)
        {
            yield return Tens[value / 10];
        }

        if (value % 10 > 0)
        {
            yield return Ones[value % 10];
        }
    }
}
