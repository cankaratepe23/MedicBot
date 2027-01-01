namespace MedicBot.Manager;

/// <param name="Extension">That belongs to the content, with the dot. The name of an upload can claim anything.</param>
/// <param name="Duration">Null if it is not known.</param>
public sealed record SoundInfo(string Extension, TimeSpan? Duration);

public interface ISoundFileManager
{
    /// <summary>Looks at the content. Returns null if it is not a sound that the bot can play.</summary>
    Task<SoundInfo?> InspectAsync(string path);

    /// <summary>
    ///     Only the kind of sound, or null if it is none. Much faster for many files, because it only looks closely at those
    ///     where the start and the name do not already decide it.
    /// </summary>
    /// <param name="fileName">The name that people gave the file.</param>
    Task<string?> GetExtensionAsync(string path, string fileName);

    /// <summary>Returns the path of a new, smaller file next to the old one, or null if that did not work.</summary>
    Task<string?> ConvertToM4aAsync(string path);
}
