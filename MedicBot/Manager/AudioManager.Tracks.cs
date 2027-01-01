using MedicBot.Exceptions;
using MedicBot.Hub;
using MedicBot.Model;
using MedicBot.Utils;
using MongoDB.Bson;
using MongoDB.Driver;
using Serilog;

namespace MedicBot.Manager;

/// <summary>Who may see and change tracks, and how they are stored. The bot commands and the web UI share these rules.</summary>
public partial class AudioManager
{
    private static readonly TimeSpan MaxDuration = TimeSpan.FromMinutes(10);

    // A name must still be free when it is saved.
    private readonly SemaphoreSlim _saving = new(1);

    // Nothing in the database remembers this. After a restart, web pages load the list once more than needed.
    private DateTime _lastDelete = DateTime.UtcNow;

    public bool CanAdd(ulong userId) => CanGetNonGlobals(userId);

    public bool CanEdit(AudioTrack track, ulong userId) => track.OwnerId == userId || userId == Constants.OwnerId;

    public bool CanDelete(AudioTrack track, ulong userId) => track.OwnerId == userId || userId == _client.CurrentUser.Id;

    public AudioTrack? FindVisibleById(string id, ulong userId)
    {
        return _audioRepository.FindById(id) is { } track && (track.IsGlobal || CanGetNonGlobals(userId)) ? track : null;
    }

    public async Task<AudioTrack> AddFileAsync(string filePath, string? name, IEnumerable<string?>? aliases, IEnumerable<string?>? tags, ulong userId)
    {
        ThrowIfCantAdd(userId);
        var cleanName = TrackText.CleanName(name);
        var track = new AudioTrack(cleanName, TrackText.CleanAliases(aliases, cleanName), TrackText.CleanTags(tags), "", userId);
        // Checked again when saving. Here only to answer before the slow part.
        ThrowIfNameTaken(track.Name, track.Aliases);

        var sound = await _soundFileManager.InspectAsync(filePath) ?? throw new NotASoundException();
        if (sound.Duration > MaxDuration)
        {
            throw new ArgumentException($"The sound is too long. The limit is {MaxDuration.TotalMinutes} minutes.");
        }

        var converted = sound.Extension is ".wav" or ".flac" ? await _soundFileManager.ConvertToM4aAsync(filePath) : null;
        try
        {
            await SaveNewAsync(track, converted ?? filePath, converted is null ? sound.Extension : ".m4a");
        }
        finally
        {
            if (converted is not null)
            {
                File.Delete(converted);
            }
        }

        Log.Information("{UserId} added {AudioTrack} from the web", userId, track);
        _hubContext.NotifyTracksChanged();
        return track;
    }

    public void ThrowIfCantAdd(ulong userId)
    {
        if (!CanAdd(userId))
        {
            throw new UnauthorizedException("You are not allowed to add sounds.");
        }
    }

    public async Task<AudioTrack> ChangeDetailsAsync(string id, string? name, IEnumerable<string?>? aliases, IEnumerable<string?>? tags, bool? isGlobal, ulong userId)
    {
        var track = FindVisibleById(id, userId) ?? throw new AudioTrackNotFoundException(id, true);
        if (!CanEdit(track, userId))
        {
            throw new UnauthorizedException("You need to be the owner of this audio track to change it.");
        }

        if (isGlobal is not null && isGlobal != track.IsGlobal && userId != Constants.OwnerId)
        {
            throw new UnauthorizedException("Only the owner of the bot decides which sounds are for every server.");
        }

        return await ChangeDetailsAsync(track.Id, current =>
        {
            var cleanName = TrackText.CleanName(name, current.Name);
            return (cleanName, TrackText.CleanAliases(aliases, cleanName, current.Aliases), TrackText.CleanTags(tags, current.Tags));
        }, isGlobal);
    }

    private async Task<AudioTrack> ChangeDetailsAsync(ObjectId id, Func<AudioTrack, (string Name, List<string> Aliases, List<string> Tags)> change,
        bool? isGlobal = null)
    {
        AudioTrack? changed;
        await _saving.WaitAsync();
        try
        {
            var current = _audioRepository.FindById(id.ToString()) ?? throw new AudioTrackNotFoundException(id.ToString(), true);
            var (name, aliases, tags) = change(current);
            // What the track already had is fine, even if an older track has the same name.
            ThrowIfNameTaken(name == current.Name ? null : name, aliases.Except(current.Aliases ?? []), id);
            changed = _audioRepository.UpdateDetails(id, name, aliases, tags, isGlobal ?? current.IsGlobal) ?? throw new AudioTrackNotFoundException(id.ToString(), true);
        }
        finally
        {
            _saving.Release();
        }

        _hubContext.NotifyTracksChanged();
        return changed;
    }

    public async Task DeleteByIdAsync(string id, ulong userId)
    {
        await DeleteAsync(FindVisibleById(id, userId) ?? throw new AudioTrackNotFoundException(id, true), userId);
    }

    /// <summary>Moves the file to the tracks folder and adds the track. The caller tells the web pages.</summary>
    private async Task SaveNewAsync(AudioTrack track, string filePath, string extension)
    {
        await _saving.WaitAsync();
        try
        {
            ThrowIfNameTaken(track.Name, track.Aliases);
            track.Path = GetFreeTrackPath(track.Name + extension);
            File.Move(filePath, track.Path);
            try
            {
                _audioRepository.Add(track);
            }
            catch
            {
                File.Delete(track.Path);
                throw;
            }
        }
        finally
        {
            _saving.Release();
        }
    }

    private void ThrowIfNameTaken(string? name, IEnumerable<string> aliases, ObjectId? except = null)
    {
        string[] names = name is null ? [..aliases] : [name, ..aliases];
        if (names.Length > 0 && _audioRepository.FindTakenName(names, except) is { } taken)
        {
            Log.Warning("An AudioTrack with the name {AudioName} already exists", taken);
            throw new AudioTrackExistsException($"An AudioTrack with the name {taken} already exists.");
        }
    }

    private string GetNewTempPath(string prefix) => string.Join('/', _tempFilesPath, $"{prefix}-{Guid.NewGuid():N}");

    private async Task<ArchiveSummary> AddArchiveAsync(string url, string extension, ulong userId)
    {
        // A generated name, never the one the user typed: everything in this folder is deleted below.
        var workPath = GetNewTempPath("import");
        var archivePath = workPath + extension;
        var summary = new ArchiveSummary();
        try
        {
            await DownloadAsync(url, archivePath);
            Log.Information("Extracting {Extension}...", extension);
            Directory.CreateDirectory(workPath);
            await ArchiveFile.ExtractAsync(archivePath, workPath, async (fileName, filePath) =>
            {
                try
                {
                    var fileExtension = await _soundFileManager.GetExtensionAsync(filePath, fileName);
                    if (fileExtension is null)
                    {
                        summary.Skip(fileName, "not a sound");
                        return;
                    }

                    await SaveNewAsync(new AudioTrack(TrackText.CleanName(Path.GetFileNameWithoutExtension(fileName)), "", userId), filePath, fileExtension);
                    summary.CountAdded();
                }
                catch (AudioTrackExistsException)
                {
                    summary.Skip(fileName, "this name already exists");
                }
                catch (ArgumentException e)
                {
                    summary.Skip(fileName, e.Message);
                }
            });
        }
        catch (Exception e) when (e is not (HttpRequestException or TimeoutException or MongoException))
        {
            // A damaged archive can cause almost any exception.
            Log.Warning(e, "Could not read an archive to the end");
            var reason = e is ArgumentException ? e.Message : "The archive can't be opened. It is damaged, has a password, or is of an unknown kind.";
            if (summary.Added == 0)
            {
                throw new ArgumentException(reason, e);
            }

            summary.Skip("(the rest)", reason);
        }
        finally
        {
            if (Directory.Exists(workPath))
            {
                Directory.Delete(workPath, true);
            }

            File.Delete(archivePath);
            if (summary.Added > 0)
            {
                _hubContext.NotifyTracksChanged();
            }
        }

        return summary.IsEmpty ? throw new ArgumentException("The archive has no files in it.") : summary;
    }
}
