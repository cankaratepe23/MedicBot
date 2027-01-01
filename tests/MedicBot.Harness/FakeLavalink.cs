using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;

namespace MedicBot.Harness;

/// <summary>A track that the bot started.</summary>
/// <param name="SinceConnected">Time since the voice connection was up, or null if it was not.</param>
public sealed record StartedTrack(string GuildId, string File, TimeSpan? SinceConnected);

/// <summary>The parts of Lavalink v4 that the bot uses. Tracks are "played" by recording them.</summary>
public sealed class FakeLavalink
{
    private sealed class Player
    {
        public JsonNode? Track { get; set; }
        public JsonNode? Voice { get; set; }
        public volatile bool Connected;
        public DateTime ConnectedAt;
    }

    private const string SessionId = "harness-lavalink";
    private readonly ConcurrentDictionary<string, Player> _players = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly List<StartedTrack> _started = [];
    private WebSocket? _socket;

    /// <summary>How long the voice connection takes after a join. Real ones need the DAVE handshake.</summary>
    public TimeSpan VoiceConnectDelay { get; set; } = TimeSpan.FromMilliseconds(50);

    /// <summary>Lavalink sends an update every five seconds. If one is sent just before the connection is up, the next one is late.</summary>
    public bool IsUpdateLate { get; set; }

    /// <summary>Refuses connections, as if Lavalink were not running.</summary>
    public bool IsDown { get; set; }

    public ConcurrentQueue<string> UnknownCalls { get; } = new();
    public bool IsConnected => _socket?.State == WebSocketState.Open;

    public List<StartedTrack> Started
    {
        get
        {
            lock (_started)
            {
                return _started.ToList();
            }
        }
    }

    public async Task HandleSocketAsync(WebSocket socket)
    {
        _socket = socket;
        await SendAsync(new JsonObject { ["op"] = "ready", ["resumed"] = false, ["sessionId"] = SessionId });
        try
        {
            while (await WebSocketText.ReceiveAsync(socket) is not null)
            {
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException)
        {
            // The bot stopped.
        }
    }

    public async Task<IResult> HandleRestAsync(HttpRequest request, string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        switch (request.Method, parts)
        {
            case ("GET", ["info"]):
                return Json(new JsonObject
                {
                    ["version"] = new JsonObject { ["semver"] = "4.2.0", ["major"] = 4, ["minor"] = 2, ["patch"] = 0, ["preRelease"] = null, ["build"] = null },
                    ["buildTime"] = 0, ["git"] = new JsonObject { ["branch"] = "harness", ["commit"] = "0", ["commitTime"] = 0 },
                    ["jvm"] = "harness", ["lavaplayer"] = "harness", ["sourceManagers"] = new JsonArray("local"),
                    ["filters"] = new JsonArray(), ["plugins"] = new JsonArray()
                });
            case ("GET", ["loadtracks"]):
            {
                var identifier = request.Query["identifier"].ToString();
                return Json(File.Exists(identifier)
                    ? new JsonObject { ["loadType"] = "track", ["data"] = TrackJson(identifier) }
                    : new JsonObject { ["loadType"] = "empty", ["data"] = new JsonObject() });
            }
            case ("PATCH", ["sessions", SessionId]):
                return Json(new JsonObject { ["resuming"] = false, ["timeout"] = 60 });
            case ("GET", ["sessions", SessionId, "players"]):
                return Json(new JsonArray(_players.Select(p => (JsonNode)PlayerJson(p.Key, p.Value)).ToArray()));
            case ("GET", ["sessions", SessionId, "players", var guildId]) when _players.TryGetValue(guildId, out var player):
                return Json(PlayerJson(guildId, player));
            case ("PATCH", ["sessions", SessionId, "players", var guildId]):
                return await UpdatePlayerAsync(guildId, (await JsonNode.ParseAsync(request.Body))!);
            case ("DELETE", ["sessions", SessionId, "players", var guildId]):
                _players.TryRemove(guildId, out _);
                return Results.NoContent();
            default:
                UnknownCalls.Enqueue($"{request.Method} /v4/{path}{request.QueryString}");
                return Results.NotFound();
        }
    }

    private async Task<IResult> UpdatePlayerAsync(string guildId, JsonNode update)
    {
        var player = _players.GetOrAdd(guildId, _ => new Player());

        if (update["voice"] is { } voice)
        {
            player.Voice = voice.DeepClone();
            if (!player.Connected)
            {
                _ = ConnectVoiceAsync(guildId, player);
            }
        }

        // Lavalink4NET sends these at the top level (older style); Lavalink v4 also has them inside "track".
        var track = update["track"] ?? update;
        var encoded = (track["encoded"] ?? track["encodedTrack"])?.ToString();
        var identifier = track["identifier"]?.ToString()
                         ?? (encoded is null ? null : Encoding.UTF8.GetString(Convert.FromBase64String(encoded)));
        if (identifier is not null)
        {
            if (!File.Exists(identifier))
            {
                return Results.BadRequest(new { timestamp = 0, status = 400, error = "Bad Request", message = $"No such file: {identifier}", path = "/" });
            }

            player.Track = TrackJson(identifier);
            lock (_started)
            {
                _started.Add(new StartedTrack(guildId, identifier, player.Connected ? DateTime.UtcNow - player.ConnectedAt : null));
            }

            await SendAsync(new JsonObject
                { ["op"] = "event", ["type"] = "TrackStartEvent", ["guildId"] = guildId, ["track"] = player.Track.DeepClone() });
        }

        return Json(PlayerJson(guildId, player));
    }

    private async Task ConnectVoiceAsync(string guildId, Player player)
    {
        await Task.Delay(VoiceConnectDelay);
        player.ConnectedAt = DateTime.UtcNow;
        player.Connected = true;
        if (IsUpdateLate)
        {
            return;
        }

        await SendAsync(new JsonObject { ["op"] = "playerUpdate", ["guildId"] = guildId, ["state"] = StateJson(player) });
    }

    private async Task SendAsync(JsonObject message)
    {
        if (_socket is not { State: WebSocketState.Open } socket)
        {
            return;
        }

        await _sendLock.WaitAsync();
        try
        {
            await socket.SendAsync(Encoding.UTF8.GetBytes(message.ToJsonString()), WebSocketMessageType.Text, true, CancellationToken.None);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private static JsonObject TrackJson(string file) => new()
    {
        ["encoded"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(file)),
        ["info"] = new JsonObject
        {
            ["identifier"] = file, ["isSeekable"] = true, ["author"] = "Unknown artist", ["length"] = 1000, ["isStream"] = false,
            ["position"] = 0, ["title"] = Path.GetFileName(file), ["uri"] = null, ["artworkUrl"] = null, ["isrc"] = null,
            ["sourceName"] = "local"
        },
        ["pluginInfo"] = new JsonObject(), ["userData"] = new JsonObject()
    };

    private static JsonObject StateJson(Player player) => new()
    {
        ["time"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ["position"] = 0, ["connected"] = player.Connected,
        ["ping"] = player.Connected ? 20 : -1
    };

    private static JsonObject PlayerJson(string guildId, Player player) => new()
    {
        ["guildId"] = guildId, ["track"] = player.Track?.DeepClone(), ["volume"] = 100, ["paused"] = false,
        ["state"] = StateJson(player), ["filters"] = new JsonObject(),
        ["voice"] = player.Voice?.DeepClone() ?? new JsonObject { ["token"] = "", ["endpoint"] = "", ["sessionId"] = "" }
    };

    private static IResult Json(JsonNode node) => Results.Text(node.ToJsonString(), "application/json");
}
