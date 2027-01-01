using MedicBot.Hub;
using MedicBot.Model;
using MedicBot.Repository;
using MedicBot.Utils;
using Microsoft.AspNetCore.SignalR;
using Newtonsoft.Json;
using Serilog;

namespace MedicBot.Manager;

public class ImportExportManager : IImportExportManager
{
    private readonly IAudioRepository _audioRepository;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IHubContext<PlaybackHub, IPlaybackClient> _hubContext;

    public ImportExportManager(IAudioRepository audioRepository, IHttpClientFactory httpClientFactory,
        IHubContext<PlaybackHub, IPlaybackClient> hubContext)
    {
        _audioRepository = audioRepository;
        _httpClientFactory = httpClientFactory;
        _hubContext = hubContext;
    }

    public async Task<int> Import(string url)
    {
        var numberOfEntriesAdded = 0;
        var client = _httpClientFactory.CreateClient();
        string jsonString;
        {
            using var stream = new MemoryStream();
            await client.DownloadAsync(url, stream);
            stream.Position = 0;
            using var streamReader = new StreamReader(stream);
            jsonString = await streamReader.ReadToEndAsync();
        }
        var deserializedObject = JsonConvert.DeserializeObject<Dictionary<string, LegacyAudioEntry>>(jsonString);
        if (deserializedObject == null)
        {
            Log.Warning("Could not convert JSON file when importing");
            throw new InvalidOperationException("Could not convert the JSON file");
        }

        try
        {
            foreach (var audioEntry in deserializedObject.Values)
            {
                Log.Verbose("Reading legacy audio entry: {@AudioEntry}", audioEntry);
                var audioTrack = new AudioTrack(
                    audioEntry.Name,
                    audioEntry.Aliases,
                    audioEntry.Collections,
                    string.Join('/', Constants.AudioTracksPath, audioEntry.FileName),
                    audioEntry.OwnerId
                );
                Log.Verbose("Converted to audio track: {@AudioTrack}", audioTrack);
                _audioRepository.Add(audioTrack);
                Log.Verbose("Added the previous audio track");
                numberOfEntriesAdded++;
            }
        }
        finally
        {
            // Also when it stopped halfway: what was added until then stays.
            if (numberOfEntriesAdded > 0)
            {
                _hubContext.NotifyTracksChanged();
            }
        }

        return numberOfEntriesAdded;
    }
}