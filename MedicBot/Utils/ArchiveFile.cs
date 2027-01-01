using System.Text;
using SharpCompress.Archives;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace MedicBot.Utils;

/// <summary>Reads .7z, .zip, .rar, .tar and .tar.gz files.</summary>
public static class ArchiveFile
{
    private static readonly string[] Extensions = [".7z", ".zip", ".rar", ".tar", ".tar.gz", ".tgz"];
    private static readonly string[] JunkNames = [".DS_Store", "Thumbs.db", "desktop.ini"];

    public static string? GetExtension(string path)
    {
        return Extensions.FirstOrDefault(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Gives each file to <paramref name="handle" />, as its name and the path where it was unpacked. Folders and files
    ///     that Windows or a Mac add by themselves are left out.
    /// </summary>
    /// <param name="workPath">An empty folder.</param>
    public static async Task ExtractAsync(string archivePath, string workPath, Func<string, string, Task> handle)
    {
        var total = 0L;
        var count = 0;
        foreach (var (entry, open) in ReadEntries(archivePath))
        {
            if (++count > Constants.MaxArchiveEntries)
            {
                throw new ArgumentException($"The archive has too many files in it. The limit is {Constants.MaxArchiveEntries}.");
            }

            // A tiny archive can contain far more than the disk can hold. The size it claims is checked first, to stop early.
            // Also for entries that nobody needs: moving on to the next one can mean unpacking them.
            ThrowIfTooLarge(total + entry.Size);
            if (entry.IsDirectory)
            {
                total += Math.Max(0, entry.Size);
                continue;
            }

            var folders = (entry.Key ?? "").Split('/', '\\');
            var name = folders[^1];
            var isJunk = name.Length == 0 || folders.Contains("__MACOSX") || name.StartsWith("._") ||
                         JunkNames.Contains(name, StringComparer.OrdinalIgnoreCase);

            // Never the path from the archive, which could lead out of the folder.
            var path = Path.Combine(workPath, $"{count}");
            await using (var source = open())
            await using (var target = isJunk ? Stream.Null : new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            {
                // Junk is read too, because the size it claims can be wrong.
                var buffer = new byte[81920];
                for (int length; (length = await source.ReadAsync(buffer)) > 0;)
                {
                    ThrowIfTooLarge(total += length);
                    await target.WriteAsync(buffer.AsMemory(0, length));
                }
            }

            if (!isJunk)
            {
                await handle(name, path);
                File.Delete(path);
            }
        }
    }

    private static IEnumerable<(IEntry Entry, Func<Stream> Open)> ReadEntries(string path)
    {
        var options = new ReaderOptions { ArchiveEncoding = new ArchiveEncoding { CustomDecoder = (bytes, index, count, _) => DecodeName(bytes.AsSpan(index, count)) } };
        // Opened here, because SharpCompress does not close the files of archives that it can't read.
        using var file = File.OpenRead(path);
        if (GetExtension(path) == ".zip")
        {
            // Through the list at the end of the file. Read from the start, some ZIP files do not say how long an entry is.
            using var zip = ArchiveFactory.OpenArchive(file, options);
            foreach (var entry in zip.Entries)
            {
                yield return (entry, entry.OpenEntryStream);
            }

            yield break;
        }

        // One after the other: entries can be packed together, and then jumping to one means unpacking all before it.
        using var sevenZip = GetExtension(path) == ".7z" ? SevenZipArchive.OpenArchive(file, options) : null;
        using var reader = sevenZip?.ExtractAllEntries() ?? ReaderFactory.OpenReader(file, options);
        while (reader.MoveToNextEntry())
        {
            yield return (reader.Entry, reader.OpenEntryStream);
        }
    }

    /// <summary>Windows still writes names into ZIP files in its old Turkish character set, without saying so.</summary>
    private static string DecodeName(ReadOnlySpan<byte> name)
    {
        try
        {
            return new UTF8Encoding(false, true).GetString(name);
        }
        catch (DecoderFallbackException)
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(857)!.GetString(name);
        }
    }

    private static void ThrowIfTooLarge(long bytes)
    {
        if (bytes > Constants.MaxExtractedBytes)
        {
            throw new ArgumentException($"The files in the archive are too large. The limit is {Constants.MaxExtractedBytes / 1024 / 1024} MB.");
        }
    }
}
