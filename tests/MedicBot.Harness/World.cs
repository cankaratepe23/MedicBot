using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MedicBot.Harness;

/// <summary>Everything a scenario can use: the fake servers, the database, the running bot and the people in it.</summary>
public sealed class World : IAsyncDisposable
{
    private readonly string _botDll;
    private readonly string _hooksDll;
    private readonly string _sandbox;
    private readonly HttpClient _http = new();
    private readonly StringBuilder _earlierLogs = new();
    private WebApplication _servers = null!;
    private int _logMark;
    private int _botNumber;
    private ulong _nextUserId = 200000000000000000;

    private World(TestDatabase database, string botDll, string hooksDll, string sandbox)
    {
        Database = database;
        _botDll = botDll;
        _hooksDll = hooksDll;
        _sandbox = sandbox;
    }

    public TestDatabase Database { get; }
    public FakeDiscord Discord { get; } = new();
    public FakeLavalink Lavalink { get; } = new();
    public FakeListener Listener { get; } = new();
    public FakeWebServices Web { get; } = new();
    public BotProcess Bot { get; private set; } = null!;

    /// <summary>The server that may play every track, and one that may only play global tracks.</summary>
    public FakeGuild Home { get; private set; } = null!;
    public FakeGuild Outside { get; private set; } = null!;

    public const ulong Text = 1001, Voice = 1002, SecondVoice = 1003, OutsideText = 2001, OutsideVoice = 2002;

    public FakeUser Owner { get; private set; } = null!;
    public FakeUser Alice { get; private set; } = null!;
    public FakeUser Bob { get; private set; } = null!;
    public FakeUser OtherBot { get; private set; } = null!;

    /// <summary>The person with the owner's ID in the bot's constants. Not in any server here.</summary>
    public FakeUser BotOwner { get; private set; } = null!;

    /// <summary>Environment variables for the bot, from its next start on.</summary>
    public Dictionary<string, string> BotSettings { get; } = [];

    public string FullLog => _earlierLogs + Bot.Log;

    public static async Task<World> CreateAsync(TestDatabase database, string botDll, string hooksDll, string sandbox)
    {
        var world = new World(database, botDll, hooksDll, sandbox);
        await world.StartServersAsync();
        world.CreatePeople();
        await world.SeedAsync();
        await world.StartBotAsync();
        return world;
    }

    private async Task StartServersAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _servers = builder.Build();
        _servers.UseWebSockets();
        _servers.Map("/gateway", async context =>
            await Discord.HandleGatewayAsync(await context.WebSockets.AcceptWebSocketAsync(), (_, _, _) => Task.CompletedTask));
        _servers.Map("/v4/websocket", async context =>
        {
            if (Lavalink.IsDown)
            {
                context.Response.StatusCode = 503;
                return;
            }

            await Lavalink.HandleSocketAsync(await context.WebSockets.AcceptWebSocketAsync());
        });
        _servers.Map("/api/v10/{**path}", (HttpRequest request, string path) => Discord.HandleRestAsync(request, path));
        _servers.Map("/attachments/{**path}", (HttpRequest request) => Discord.HandleCdn(request));
        _servers.Map("/version", () => "4.2.0");
        _servers.MapPost("/listener", (HttpRequest request) => Listener.HandleRequestAsync(request));
        _servers.MapGet("/listener", (HttpContext context) => Listener.SendEventsAsync(context));
        _servers.MapGet("/gts", (HttpRequest request) => Web.TurkishAsync(request));
        _servers.MapGet("/api/v2/entries/en/{word}", (HttpRequest request, string word) => Web.EnglishAsync(request, word));
        _servers.MapGet("/v1/timingsByCity/{date}", (HttpRequest request, string date) => Web.PrayerTimesAsync(request, date));
        _servers.Map("/v4/{**path}", (HttpRequest request, string path) => Lavalink.HandleRestAsync(request, path));
        await _servers.StartAsync();
        Discord.BaseUrl = new Uri(_servers.Urls.First());
    }

    private void CreatePeople()
    {
        // The bot only plays non-global tracks in the servers listed in its constants.
        var constants = File.ReadAllText(Path.Combine(_botDll, "..", "..", "..", "Utils", "Constants.cs"));
        var whitelisted = ulong.Parse(Regex.Match(constants, @"WhitelistedGuilds\s*=\s*new\(\)\s*\{\s*(\d+)").Groups[1].Value);

        Owner = new FakeUser(100000000000000001, "owner");
        Alice = new FakeUser(100000000000000002, "alice");
        Bob = new FakeUser(100000000000000003, "bob");
        OtherBot = new FakeUser(100000000000000004, "otherbot", true);
        BotOwner = new FakeUser(ulong.Parse(Regex.Match(constants, @"OwnerId\s*=\s*(\d+)").Groups[1].Value), "botowner");
        Discord.ApplicationOwner = Owner;
        Discord.Users.AddRange([Owner, Alice, Bob, OtherBot, BotOwner]);

        Home = new FakeGuild(whitelisted, "Home");
        Home.Members.AddRange([Owner, FakeDiscord.Bot, Alice, Bob, OtherBot]);
        Home.Channels[Text] = ("text", 0);
        Home.Channels[Voice] = ("Voice", 2);
        Home.Channels[SecondVoice] = ("Second voice", 2);
        Outside = new FakeGuild(777000000000000000, "Outside");
        Outside.Members.AddRange([Owner, FakeDiscord.Bot, Alice]);
        Outside.Channels[OutsideText] = ("text", 0);
        Outside.Channels[OutsideVoice] = ("Voice", 2);
        Discord.Guilds.AddRange([Home, Outside]);
    }

    /// <summary>Starts the bot and waits until it is connected everywhere.</summary>
    public async Task StartBotAsync()
    {
        var folder = Path.Combine(_sandbox, $"bot{++_botNumber}");
        if (_botNumber == 1)
        {
            SeedFiles(folder);
        }
        else
        {
            folder = Bot.Folder;
            _earlierLogs.AppendLine(Bot.Log).AppendLine("=== bot restarted ===");
            await Bot.DisposeAsync();
        }

        Bot = BotProcess.Start(_botDll, _hooksDll, folder, Discord.BaseUrl, Database, BotSettings);
        try
        {
            await Wait.UntilAsync("the bot to start", () =>
            {
                Check.That(!Bot.HasExited, "The bot stopped while starting.");
                return Bot.Log.Contains("Started tracking") && (Lavalink.IsConnected || Lavalink.IsDown) && Bot.Log.Contains("Application started");
            }, 30);
        }
        catch (CheckFailedException e)
        {
            throw new InvalidOperationException($"{e.Message} Bot log:\n{Bot.Log}");
        }
    }

    public async Task StopBotAsync() => await Bot.DisposeAsync();

    #region Test data

    private static readonly (string Name, string[] Aliases, string[] Tags, bool Global)[] SeedTracks =
    [
        ("adam akıllı", [], [], true),
        ("hoppala", [], [], false),
        ("şarkı", ["türkü"], ["müzik"], false),
        ("ışık", [], ["müzik"], false),
        ("zurna bir", [], [], false),
        ("zurna iki", [], [], true),
        ("dosyasız", [], ["kayıp"], false)
    ];

    private async Task SeedAsync()
    {
        foreach (var track in SeedTracks)
        {
            await InsertTrackAsync(track.Name, track.Aliases, track.Tags, track.Global);
        }

        // Keeps the run short. The scenario about the first sound turns it back on.
        await Database.Settings.InsertOneAsync(new BsonDocument { { "Key", "join_play_settle_ms" }, { "Value", 0 } });
        await Task.WhenAll(SeedTracks.Select(t => TestDatabase.UntilSearchableAsync(Database.Tracks, t.Name)));
    }

    private static void SeedFiles(string folder)
    {
        Directory.CreateDirectory(Path.Combine(folder, "res"));
        foreach (var track in SeedTracks.Where(t => t.Name != "dosyasız"))
        {
            File.WriteAllBytes(Path.Combine(folder, "res", track.Name + ".wav"), Samples.Wav());
        }
    }

    public async Task InsertTrackAsync(string name, string[] aliases, string[] tags, bool global)
    {
        await Database.Tracks.InsertOneAsync(new BsonDocument
        {
            { "_id", ObjectId.GenerateNewId() }, { "Name", name }, { "Aliases", new BsonArray(aliases) }, { "Tags", new BsonArray(tags) },
            { "Path", $"res/{name}.wav" }, { "OwnerId", (long)Alice.Id }, { "LastModifiedAt", DateTime.UtcNow.AddDays(-1) },
            { "LastPriceUpdateAt", BsonNull.Value }, { "Price", 0 }, { "IsGlobal", global }
        });
    }

    #endregion

    /// <summary>Puts people, prices, points and mutes back to the start, so scenarios do not influence each other.</summary>
    public async Task ResetAsync()
    {
        if (Bot.HasExited || !Discord.IsConnected)
        {
            await StartBotAsync();
        }

        foreach (var guild in Discord.Guilds)
        {
            foreach (var user in guild.Members.Where(m => m != FakeDiscord.Bot && guild.VoiceChannelOfUser.ContainsKey(m.Id)))
            {
                await Discord.MoveAsync(user, guild, null);
            }
        }

        await SettleAsync();
        await PlaysLoggedAsync();
        await Database.Points.DeleteManyAsync(FilterDefinition<BsonDocument>.Empty);
        await Database.Mutes.DeleteManyAsync(FilterDefinition<BsonDocument>.Empty);
        await Database.Tracks.UpdateManyAsync(FilterDefinition<BsonDocument>.Empty,
            Builders<BsonDocument>.Update.Set("Price", 0).Set("LastPriceUpdateAt", BsonNull.Value));
        SetClock(null);
        Web.Mode = ServiceMode.Works;
        _logMark = Bot.Log.Length;
    }

    /// <summary>A play charges points and writes its log entry after the sound starts. Waits until that is done. Intros and links do neither.</summary>
    public Task PlaysLoggedAsync()
    {
        return Wait.UntilAsync("all plays to be logged", TimeSpan.FromSeconds(5), async () =>
            await Database.PlaybackLogs.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty) ==
            Lavalink.Started.Count(s => !s.File.StartsWith("https:")) - Regex.Count(FullLog, "Played the intro"));
    }

    /// <summary>
    ///     Waits until the bot has handled everything sent before this call. Its events run in order per connection, so a
    ///     command that answers at once works as a marker.
    /// </summary>
    public async Task SettleAsync()
    {
        await AskAsync(Owner, "*setting get default_score");
        await Task.Delay(50);
    }

    public IEnumerable<string> InterestingLogLines()
    {
        var log = Bot.Log;
        return log[Math.Min(_logMark, log.Length)..].Split('\n').Select(l => l.TrimEnd())
            .Where(l => l.Length > 0 && !l.Contains("[DBG]") && !l.Contains("HttpClient.") && !l.Contains("HTTP request")
                        && !l.Contains("HTTP response") && !l.Contains("at Microsoft.AspNetCore.")).TakeLast(12);
    }

    #region Talking to the bot

    /// <summary>A user the bot has not seen before, with a full balance.</summary>
    public FakeUser NewUser(string name) => new(++_nextUserId, name);

    /// <summary>Sends a command and waits for the bot's first answer to it, either a message or a reaction.</summary>
    public async Task<BotAction> AskAsync(FakeUser user, string command, params FakeAttachment[] files)
    {
        return await AskInAsync(Text, user, command, files);
    }

    public async Task<BotAction> AskInAsync(ulong channel, FakeUser user, string command, params FakeAttachment[] files)
    {
        var mark = Discord.Mark();
        var id = await Discord.SayAsync(user, channel, command, files);
        BotAction? answer = null;
        await Wait.UntilAsync($"an answer to '{command}'",
            () => (answer = Discord.ActionsSince(mark).Find(a => a.ReplyTo == id || (a.ReplyTo is null && a.ChannelId == channel))) is not null);
        return answer!;
    }

    public async Task ExpectThumbsUpAsync(FakeUser user, string command, params FakeAttachment[] files)
    {
        var answer = await AskAsync(user, command, files);
        Check.That(answer is { Kind: "reaction", Text: "👍" }, $"'{command}' should get 👍, but the bot answered: {answer.VisibleText}");
    }

    public async Task<string> ExpectTextAsync(FakeUser user, string command, string expected, params FakeAttachment[] files)
    {
        var answer = await AskAsync(user, command, files);
        Check.Contains(expected, answer.VisibleText, $"Answer to '{command}'");
        return answer.VisibleText;
    }

    /// <summary>Sends a play command and returns the track Lavalink started. Fails if the bot answers with an error.</summary>
    public async Task<StartedTrack> PlayAsync(FakeUser user, string command, ulong channel = Text)
    {
        var started = Lavalink.Started.Count;
        var mark = Discord.Mark();
        await Discord.SayAsync(user, channel, command);
        await Wait.UntilAsync($"'{command}' to start a track", () =>
        {
            var error = Discord.ActionsSince(mark).Find(a => a.Kind == "message");
            Check.That(error is null, $"'{command}' should play, but the bot answered: {error?.Text}");
            return Lavalink.Started.Count > started;
        }, 6);
        return Lavalink.Started[started];
    }

    /// <summary>Checks that nothing happens: no answer and no track.</summary>
    public async Task ExpectSilenceAsync(Func<Task> action, string what)
    {
        var mark = Discord.Mark();
        var started = Lavalink.Started.Count;
        await action();
        await Task.Delay(400);
        Check.Equal(0, Discord.ActionsSince(mark).Count, $"Answers to {what}");
        Check.Equal(started, Lavalink.Started.Count, $"Tracks started by {what}");
    }

    public async Task<int> PointsAsync(FakeUser user)
    {
        var document = await Database.Points.Find(new BsonDocument("_id", (long)user.Id)).FirstOrDefaultAsync();
        return document?["Score"].ToInt32() ?? 0;
    }

    public async Task SetPointsAsync(FakeUser user, int points)
    {
        await Database.Points.ReplaceOneAsync(new BsonDocument("_id", (long)user.Id),
            new BsonDocument { { "_id", (long)user.Id }, { "Score", points } }, new ReplaceOptions { IsUpsert = true });
    }

    public async Task<BsonDocument?> TrackAsync(string name)
    {
        return await Database.Tracks.Find(new BsonDocument("Name", name)).FirstOrDefaultAsync();
    }

    public string InBotFolder(string path) => Path.Combine(Bot.Folder, path);

    /// <summary>Stops the bot's clock at a time in Turkey, or lets it run again. Only for features that use TimeProvider.</summary>
    public void SetClock(DateTime? inTurkey)
    {
        var file = InBotFolder("harness-clock.txt");
        if (inTurkey is null)
        {
            File.Delete(file);
            return;
        }

        // Moved into place, so the bot never reads half of it.
        File.WriteAllText(file + ".new", new DateTimeOffset(DateTime.SpecifyKind(inTurkey.Value, DateTimeKind.Unspecified), TimeSpan.FromHours(3)).UtcTicks.ToString());
        File.Move(file + ".new", file, true);
    }

    #endregion

    #region Web API

    public async Task<HttpResponseMessage> CallApiAsync(HttpMethod method, string path, FakeUser? user, Action<HttpRequestMessage>? change = null)
    {
        var request = new HttpRequestMessage(method, new Uri(Bot.Url, path));
        if (user is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", SignToken(user));
        }

        change?.Invoke(request);
        return await _http.SendAsync(request);
    }

    public async Task<JsonNode> GetJsonAsync(string path, FakeUser user)
    {
        using var response = await CallApiAsync(HttpMethod.Get, path, user);
        var body = await response.Content.ReadAsStringAsync();
        Check.Equal(200, (int)response.StatusCode, $"GET {path} ({body[..Math.Min(body.Length, 300)]})");
        return JsonNode.Parse(body)!;
    }

    private static string SignToken(FakeUser user)
    {
        var header = Encode("""{"alg":"HS256","typ":"JWT"}"""u8);
        var expires = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds();
        var payload = Encode(Encoding.UTF8.GetBytes($$"""{"nameid":"{{user.Id}}","exp":{{expires}}}"""));
        var signature = HMACSHA256.HashData(Convert.FromBase64String(BotProcess.JwtSecret), Encoding.ASCII.GetBytes($"{header}.{payload}"));
        return $"{header}.{payload}.{Encode(signature)}";

        static string Encode(ReadOnlySpan<byte> bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    #endregion

    public async ValueTask DisposeAsync()
    {
        await Bot.DisposeAsync();
        await _servers.DisposeAsync();
        _http.Dispose();
    }
}
