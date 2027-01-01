using MedicBot.Exceptions;
using MedicBot.Model;
using MedicBot.Utils;
using Microsoft.AspNetCore.Mvc;
using MimeTypes;
using Serilog;

namespace MedicBot.Controller;

public static class ControllerExtensions
{
    /// <summary>The answer for a request that failed, as text that the web UI can show to the person.</summary>
    public static IActionResult Failed(this ControllerBase controller, Exception exception)
    {
        var status = exception switch
        {
            AudioTrackNotFoundException => StatusCodes.Status404NotFound,
            UnauthorizedException => StatusCodes.Status403Forbidden,
            AudioTrackExistsException => StatusCodes.Status409Conflict,
            FileTooLargeException => StatusCodes.Status413PayloadTooLarge,
            NotASoundException => StatusCodes.Status415UnsupportedMediaType,
            ArgumentException => StatusCodes.Status400BadRequest,
            // Nobody reads this answer any more.
            OperationCanceledException when controller.HttpContext.RequestAborted.IsCancellationRequested => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status500InternalServerError
        };
        if (status != StatusCodes.Status500InternalServerError)
        {
            return controller.StatusCode(status, exception.Message);
        }

        Log.Error(exception, "{Method} {Path} failed", controller.Request.Method, controller.Request.Path);
        return controller.StatusCode(status, "Something went wrong. Please try again later.");
    }

    /// <summary>
    ///     Sends the sound of a track. Answers 304 if the browser already has it, and sends parts of it, which players need
    ///     to jump to another position.
    /// </summary>
    public static IActionResult SoundFile(this ControllerBase controller, AudioTrack track, bool download)
    {
        var path = Path.GetFullPath(track.Path);
        if (!System.IO.File.Exists(path))
        {
            Log.Warning("File {FilePath} does not exist, cannot send it", path);
            return controller.NotFound($"The file of {track.Name} does not exist.");
        }

        controller.Response.Headers.CacheControl = "no-cache";
        controller.Response.Headers.XContentTypeOptions = "nosniff";
        var extension = Path.GetExtension(path);
        return controller.PhysicalFile(path, GetContentType(extension), download ? track.Name + extension : null,
            track.LastModifiedAt ?? track.Id.CreationTime, null!, true);
    }

    /// <summary>
    ///     *add takes files of any kind. A web page among them must not open as a page, because it could then act in the name
    ///     of whoever opens it.
    /// </summary>
    private static string GetContentType(string extension)
    {
        var type = extension.ToLowerInvariant() == ".m4a" ? "audio/mp4" : extension.Length > 1 ? MimeTypeMap.GetMimeType(extension) : "";
        return type.StartsWith("audio/") || type.StartsWith("video/") ? type : "application/octet-stream";
    }
}
