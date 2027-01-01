namespace MedicBot.Voice.Matching;

internal static class EditDistance
{
    /// <summary>
    ///     The number of letters to change, add or remove to get from <paramref name="heard" /> to each beginning of
    ///     <paramref name="name" />. The entry at i is for the first i letters, so the last one is for the whole name.
    /// </summary>
    public static void ToBeginnings(ReadOnlySpan<char> heard, ReadOnlySpan<char> name, Span<int> distances)
    {
        for (var j = 0; j <= name.Length; j++)
        {
            distances[j] = j;
        }

        for (var i = 1; i <= heard.Length; i++)
        {
            var diagonal = distances[0];
            distances[0] = i;
            for (var j = 1; j <= name.Length; j++)
            {
                var changed = diagonal + (heard[i - 1] == name[j - 1] ? 0 : 1);
                diagonal = distances[j];
                distances[j] = Math.Min(changed, Math.Min(distances[j], distances[j - 1]) + 1);
            }
        }
    }

    public static int Between(ReadOnlySpan<char> heard, ReadOnlySpan<char> name)
    {
        Span<int> distances = name.Length < 256 ? stackalloc int[name.Length + 1] : new int[name.Length + 1];
        ToBeginnings(heard, name, distances);
        return distances[name.Length];
    }
}
