using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MedicBot.Utils;

/// <summary>
///     Names, aliases and tags of tracks, in the form that is stored. The same for commands, archives and the web UI, or
///     a track added in one place could not be found from another.
/// </summary>
public static partial class TrackText
{
    public const int MaxNameLength = 100;
    private const int MaxTagLength = 50;
    private const int MaxCount = 30;

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr");

    /// <summary>As commands are typed in Discord: <see cref="StringLowercaseConverter" /> does it to every argument.</summary>
    public static string ToTurkishLower(this string text) => text.ToLower(Turkish);

    /// <param name="current">What the track has now. Older tracks can have names that are not allowed any more, and may keep them.</param>
    /// <exception cref="ArgumentException">With a message for the person, if the name can't be used.</exception>
    public static string CleanName(string? name, string? current = null)
    {
        if (name is not null && name == current)
        {
            return current;
        }

        var cleaned = Clean(name);
        if (cleaned.Length == 0)
        {
            throw new ArgumentException("The name is invalid, because it is empty.");
        }

        ThrowIfTooLong(cleaned, MaxNameLength, "name");
        if (!cleaned.IsValidFileName() || cleaned.Any(char.IsControl))
        {
            throw new ArgumentException("The name has invalid characters. It can't contain \" < > | : * ? \\ or /");
        }

        return cleaned;
    }

    public static List<string> CleanAliases(IEnumerable<string?>? aliases, string name, List<string>? current = null)
    {
        return CleanAll(aliases, current ?? [], MaxNameLength, "alias", "aliases").Where(a => a != name).ToList();
    }

    public static List<string> CleanTags(IEnumerable<string?>? tags, List<string>? current = null)
    {
        return CleanAll(tags, current ?? [], MaxTagLength, "tag", "tags");
    }

    private static List<string> CleanAll(IEnumerable<string?>? texts, List<string> current, int maxLength, string kind, string kinds)
    {
        var cleaned = (texts ?? []).Select(t => t is not null && current.Contains(t) ? t : Clean(t)).Where(t => t.Length > 0).Distinct().ToList();
        if (cleaned.Count > Math.Max(MaxCount, current.Count))
        {
            throw new ArgumentException($"There are too many {kinds}. The limit is {MaxCount}.");
        }

        foreach (var text in cleaned.Except(current))
        {
            ThrowIfTooLong(text, maxLength, kind);
            // "tag:name" is how people search inside a tag.
            if (text.Contains(':') || text.Any(char.IsControl))
            {
                throw new ArgumentException($"The {kind} has invalid characters. It can't contain :");
            }
        }

        return cleaned;
    }

    // Composed, because a Mac writes "ş" in file names as two characters, and then it is not equal to a typed "ş".
    private static string Clean(string? text)
    {
        return OuterSpacesAndDots().Replace((text ?? "").Normalize(NormalizationForm.FormC), "").ToTurkishLower();
    }

    private static void ThrowIfTooLong(string text, int maxLength, string kind)
    {
        if (text.Length > maxLength)
        {
            throw new ArgumentException($"The {kind} is too long. The limit is {maxLength} characters.");
        }
    }

    [GeneratedRegex(@"^[\s.]+|(?<![\s.])[\s.]+$")]
    private static partial Regex OuterSpacesAndDots();
}
