using System.Text.RegularExpressions;

namespace MedicBot.Chat;

/// <param name="IsSahur">About the end of sahur, not about iftar.</param>
/// <param name="AsksHowLong">"How long until iftar", which after the evening call means tomorrow. Otherwise "was it already".</param>
internal sealed partial record IftarQuestion(bool IsSahur, bool AsksHowLong, string? Province)
{
    private const int MaxLength = 120;

    /// <summary>Returns null for everything that is not a question about the time of iftar or sahur.</summary>
    public static IftarQuestion? Parse(string message)
    {
        if (message.Length > MaxLength)
        {
            return null;
        }

        var words = NotInWord().Replace(Apostrophe().Replace(TurkishProvinces.Fold(message), "'"), " ").Split(' ')
            .Select(w => w.Trim('\'')).Where(w => w.Length > 0).ToArray();
        var text = string.Join(' ', words).Replace("'", "");
        var iftar = Iftar().Match(text);
        var sahur = Sahur().Match(text);
        if (!iftar.Success && !sahur.Success)
        {
            // Just "the call" is the evening one only when somebody asks if it was already.
            if (!AnyCall().IsMatch(text) || !WasCalled().IsMatch(text) || OtherPrayer().IsMatch(text))
            {
                return null;
            }
        }

        var asksHowLong = HowLong().IsMatch(text);
        // With this, the rest of the message can be about anything.
        var isClear = HowLongUntil().IsMatch(text);
        if (!isClear && ((!asksHowLong && !When().IsMatch(text) && !WasCalled().IsMatch(text)) || NotAboutTime().IsMatch(text)))
        {
            return null;
        }

        var isSahur = sahur.Success && (!iftar.Success || sahur.Index < iftar.Index);
        if (!isSahur && !isClear && OtherDay().IsMatch(text))
        {
            // The answers are about today. In the evening, "tomorrow's sahur" is the next one anyway.
            return null;
        }

        return new IftarQuestion(isSahur, asksHowLong, words.Select(TurkishProvinces.Find).FirstOrDefault(p => p is not null));
    }

    // All of these see folded text: small letters from a to z.

    // No "iftarda" or "iftardan": those are about the meal.
    [GeneratedRegex(@"\b(iftar(a|i|in|imiz|imiza)?|aksam ezan(i|in|ina|inin)?)\b")]
    private static partial Regex Iftar();

    [GeneratedRegex(@"\b(sahur(a|u|un)?|imsa(k|ka|ki|kin|ga|gi|gin))\b")]
    private static partial Regex Sahur();

    [GeneratedRegex(@"\bezan(i|lar)?\b")]
    private static partial Regex AnyCall();

    [GeneratedRegex(@"\b(sabah|oglen?|ikindi|yatsi|cuma)\b")]
    private static partial Regex OtherPrayer();

    [GeneratedRegex(@"\b(ne ?kadar|kac (saat|dakika|dakka|dk|kaldi|var)|kal(di|mis) ?mi)\b")]
    private static partial Regex HowLong();

    // "iftara ne kadar kaldı", "ne kadar var iftara", "iftara çok kaldı mı", but not "yarın iftara ne kadar var".
    [GeneratedRegex("""
        (?<!\b(yarin(ki)?|dun(ku)?)\ )\b(iftar(imiz)?a|aksam\ ezanina|sahura|imsa[kg]a)\ ((?!yarin|dun)\w+\ )?
            ( (ne\ ?kadar|kac\ (saat|dakika|dakka|dk))\ (daha\ )?(kaldi|kalmis|var) | (cok|az)\ kal(di|mis)\ ?mi )\b
        | \b(ne\ ?kadar|kac\ (saat|dakika|dakka|dk))\ (daha\ )?(kaldi|kalmis|var)\ (iftar(imiz)?a|aksam\ ezanina|sahura|imsa[kg]a)\b
        """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex HowLongUntil();

    [GeneratedRegex(@"\b(kac|kac(ta|da)\w*|ne ?zaman)\b")]
    private static partial Regex When();

    [GeneratedRegex(@"\bok(un)?(du|mus) ?mu\b")]
    private static partial Regex WasCalled();

    // "How many people come to iftar", "what does the iftar menu cost".
    [GeneratedRegex(@"\b(kac|ne ?kadar) (gun|kere|kez|defa|tane|cesit|kisi|kilo|kalori|para|ucret|yemek|yedi|harca|tut)|\b(lira|tl|fiyat|menu)")]
    private static partial Regex NotAboutTime();

    [GeneratedRegex(@"\b(yarin(ki)?|dun(ku)?)\b")]
    private static partial Regex OtherDay();

    [GeneratedRegex("[’‘`´ʼ]")]
    private static partial Regex Apostrophe();

    [GeneratedRegex(@"[^\p{L}\p{Nd}']+")]
    private static partial Regex NotInWord();
}
