using System.Text;
using MedicBot.Exceptions;
using MedicBot.Utils;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace MedicBot.Controller;

/// <summary>
///     A form with a sound in it. Read piece by piece, straight into the folder for temporary files, so that a file that
///     is too large is noticed early. The file is deleted at the end, if nobody moved it.
/// </summary>
public sealed class UploadForm : IDisposable
{
    /// <summary>
    ///     For the whole request, with parts that nobody asked for. Far more than a file may have: browsers only show an answer
    ///     after they sent everything, and an error if the connection is closed before.
    /// </summary>
    public const long MaxRequestBytes = 250 * 1024 * 1024;

    private const long MaxFileBytes = 50 * 1024 * 1024;
    private const int MaxTextLength = 1000;
    private const int MaxParts = 100;

    public string FilePath { get; } = Path.Combine(Constants.TempFilesPath, $"upload-{Guid.NewGuid():N}");
    public string? Name { get; private set; }
    public List<string> Aliases { get; } = [];
    public List<string> Tags { get; } = [];

    public static async Task<UploadForm> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        var form = new UploadForm();
        try
        {
            await form.ReadPartsAsync(request, cancellationToken);
            return form;
        }
        catch (Exception e)
        {
            form.Dispose();
            if (e is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge })
            {
                throw new FileTooLargeException(MaxFileBytes);
            }

            throw e is IOException or InvalidDataException ? new ArgumentException("The upload did not arrive completely. Please try again.", e) : e;
        }
    }

    private async Task ReadPartsAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var type) || !type.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase) ||
            HeaderUtilities.RemoveQuotes(type.Boundary).Value is not { Length: > 0 } boundary)
        {
            throw new ArgumentException("This is not an upload.");
        }

        var reader = new MultipartReader(boundary, request.Body);
        for (var parts = 0; await reader.ReadNextSectionAsync(cancellationToken) is { } part; parts++)
        {
            if (parts == MaxParts)
            {
                throw new ArgumentException("The form has too many parts.");
            }

            switch (HeaderUtilities.RemoveQuotes(part.GetContentDispositionHeader()?.Name ?? "").Value)
            {
                case "file":
                    await SaveFileAsync(part.Body, cancellationToken);
                    break;
                case "name":
                    Name = await ReadTextAsync(part.Body, cancellationToken);
                    break;
                case "aliases":
                    Aliases.Add(await ReadTextAsync(part.Body, cancellationToken));
                    break;
                case "tags":
                    Tags.Add(await ReadTextAsync(part.Body, cancellationToken));
                    break;
            }
        }

        if (!File.Exists(FilePath))
        {
            throw new ArgumentException("There is no file in the upload.");
        }
    }

    private async Task SaveFileAsync(Stream source, CancellationToken cancellationToken)
    {
        if (File.Exists(FilePath))
        {
            throw new ArgumentException("Please upload one file at a time.");
        }

        await using var target = new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write);
        var buffer = new byte[81920];
        var total = 0L;
        for (int count; (count = await source.ReadAsync(buffer, cancellationToken)) > 0;)
        {
            total += count;
            if (total <= MaxFileBytes)
            {
                await target.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
            }
        }

        // Only after the last byte, or browsers would not show the answer.
        if (total > MaxFileBytes)
        {
            throw new FileTooLargeException(MaxFileBytes);
        }
    }

    private static async Task<string> ReadTextAsync(Stream source, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(source, Encoding.UTF8);
        var buffer = new char[MaxTextLength + 1];
        var length = await reader.ReadBlockAsync(buffer, cancellationToken);
        return length <= MaxTextLength ? new string(buffer, 0, length) : throw new ArgumentException("A text in the form is too long.");
    }

    public void Dispose() => File.Delete(FilePath);
}
