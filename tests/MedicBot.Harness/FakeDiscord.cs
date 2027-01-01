using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MedicBot.Harness;

public sealed record FakeUser(ulong Id, string Name, bool IsBot = false);

/// <param name="ClaimedLength">If set, the download claims to have this many bytes.</param>
public sealed record FakeAttachment(string FileName, byte[] Content, long? ClaimedLength = null);

public sealed class FakeGuild(ulong id, string name)
{
    public ulong Id { get; } = id;
    public string Name { get; } = name;
    public List<FakeUser> Members { get; } = [];
    public Dictionary<ulong, (string Name, int Type)> Channels { get; } = [];
    public ConcurrentDictionary<ulong, ulong> VoiceChannelOfUser { get; } = new();
}

/// <summary>Something the bot did: sent a message or added a reaction.</summary>
public sealed record BotAction(
    string Kind, ulong ChannelId, ulong MessageId, ulong? ReplyTo, string Text, JsonNode? Payload, List<FakeAttachment> Files)
{
    /// <summary>Message text plus embed titles, descriptions and fields, as a user would read it.</summary>
    public string VisibleText
    {
        get
        {
            var text = new StringBuilder(Text);
            foreach (var embed in Payload?["embeds"]?.AsArray() ?? [])
            {
                text.Append('\n').Append(embed?["title"]).Append('\n').Append(embed?["description"]);
                foreach (var row in embed?["fields"]?.AsArray() ?? [])
                {
                    text.Append('\n').Append(row?["name"]).Append(": ").Append(row?["value"]);
                }
            }

            return text.ToString();
        }
    }
}

/// <summary>
///     The parts of Discord's REST API, CDN and gateway that the bot uses, plus methods to act as users.
/// </summary>
public sealed class FakeDiscord
{
    public static readonly FakeUser Bot = new(900000000000000001, "MedicBot", true);

    // Everything except Administrator and Manage Server. The owner of a server can do those anyway.
    private static readonly string MemberPermissions = (9007199254740991 & ~0x8L & ~0x20L).ToString();
    private static readonly string Joined = DateTimeOffset.UnixEpoch.AddYears(50).ToString("o");

    private readonly List<BotAction> _actions = [];
    private readonly ConcurrentDictionary<string, FakeAttachment> _cdn = new();
    private readonly ConcurrentDictionary<ulong, JsonObject> _messages = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private WebSocket? _gateway;
    private int _sequence;
    private long _nextId = 1_400_000_000_000_000_000;

    public List<FakeGuild> Guilds { get; } = [];
    public List<FakeUser> Users { get; } = [Bot];
    public FakeUser? ApplicationOwner { get; set; }
    public Uri BaseUrl { get; set; } = null!;

    /// <summary>Calls the fake does not know. The run fails if there are any, so gaps in the fake stay visible.</summary>
    public ConcurrentQueue<string> UnknownCalls { get; } = new();

    public int Identifies { get; private set; }
    public int Resumes { get; private set; }

    /// <summary>Refuses the next attempt to continue a dropped session, as Discord does after a long gap.</summary>
    public bool RefuseNextResume { get; set; }

    /// <summary>How long Discord takes to put the bot into a voice channel.</summary>
    public TimeSpan BotJoinDelay { get; set; }

    public bool IsConnected => _gateway?.State == WebSocketState.Open;

    private ulong NewId() => (ulong)Interlocked.Increment(ref _nextId);

    #region Acting as users

    /// <summary>Sends a message as a user and returns its ID, which the bot's replies and reactions refer to.</summary>
    public async Task<ulong> SayAsync(FakeUser user, ulong channelId, string text, params FakeAttachment[] attachments)
    {
        var id = NewId();
        var guild = Guilds.FirstOrDefault(g => g.Channels.ContainsKey(channelId));
        var files = new JsonArray();
        foreach (var attachment in attachments)
        {
            var attachmentId = NewId();
            var path = $"/attachments/{channelId}/{attachmentId}/{Uri.EscapeDataString(attachment.FileName)}";
            _cdn[path] = attachment;
            // Like the real CDN, the link only works together with its signature.
            files.Add(new JsonObject
            {
                ["id"] = attachmentId.ToString(), ["filename"] = attachment.FileName, ["size"] = attachment.Content.Length,
                ["url"] = $"https://cdn.discordapp.com{path}?ex=6a1b&is=6a0a&hm=signed&",
                ["proxy_url"] = $"https://media.discordapp.net{path}?ex=6a1b&is=6a0a&hm=signed&"
            });
        }

        var message = MessageJson(id, channelId, user, text, files);
        if (guild is not null)
        {
            message["guild_id"] = guild.Id.ToString();
            message["member"] = MemberJson(user, false);
        }

        _messages[id] = message;
        await DispatchAsync("MESSAGE_CREATE", message.DeepClone());
        return id;
    }

    public async Task ReactAsync(FakeUser user, FakeGuild guild, ulong channelId, ulong messageId, string emoji)
    {
        await DispatchAsync("MESSAGE_REACTION_ADD", new JsonObject
        {
            ["user_id"] = user.Id.ToString(), ["channel_id"] = channelId.ToString(), ["message_id"] = messageId.ToString(),
            ["guild_id"] = guild.Id.ToString(), ["member"] = MemberJson(user, true), ["type"] = 0, ["burst"] = false,
            ["message_author_id"] = Bot.Id.ToString(), ["emoji"] = new JsonObject { ["id"] = null, ["name"] = emoji }
        });
    }

    /// <summary>Moves a user to a voice channel, or out of voice when the channel is null.</summary>
    public async Task MoveAsync(FakeUser user, FakeGuild guild, ulong? channelId)
    {
        if (channelId is null)
        {
            guild.VoiceChannelOfUser.TryRemove(user.Id, out _);
        }
        else
        {
            guild.VoiceChannelOfUser[user.Id] = channelId.Value;
        }

        await DispatchAsync("VOICE_STATE_UPDATE", VoiceStateJson(user, guild, channelId, true));
    }

    /// <summary>Mutes or unmutes the own microphone. Discord sends the same event as for joining.</summary>
    public async Task SetMicrophoneAsync(FakeUser user, FakeGuild guild, bool isMuted)
    {
        var state = VoiceStateJson(user, guild, guild.VoiceChannelOfUser[user.Id], true);
        state["self_mute"] = isMuted;
        await DispatchAsync("VOICE_STATE_UPDATE", state);
    }

    /// <summary>A server goes down, as in an outage at Discord. The connection of the bot stays.</summary>
    public Task TakeDownAsync(FakeGuild guild) =>
        DispatchAsync("GUILD_DELETE", new JsonObject { ["id"] = guild.Id.ToString(), ["unavailable"] = true });

    public Task BringBackAsync(FakeGuild guild) => DispatchAsync("GUILD_CREATE", GuildJson(guild));

    /// <summary>Drops the gateway connection without a goodbye, as a network failure does.</summary>
    public void DropConnection() => _gateway?.Abort();

    #endregion

    #region Watching the bot

    public int Mark()
    {
        lock (_actions)
        {
            return _actions.Count;
        }
    }

    public List<BotAction> ActionsSince(int mark)
    {
        lock (_actions)
        {
            return _actions.Skip(mark).ToList();
        }
    }

    private void Record(BotAction action)
    {
        lock (_actions)
        {
            _actions.Add(action);
        }
    }

    #endregion

    #region REST and CDN

    /// <summary>The next calls that get a 503, as in a short Discord outage.</summary>
    public int FailingCalls;

    public async Task<IResult> HandleRestAsync(HttpRequest request, string path)
    {
        if (Volatile.Read(ref FailingCalls) > 0)
        {
            Interlocked.Decrement(ref FailingCalls);
            return Results.StatusCode(503);
        }

        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        switch (request.Method, parts)
        {
            case ("GET", ["gateway", "bot"]):
                return Json(new JsonObject
                {
                    ["url"] = $"ws://{BaseUrl.Authority}/gateway", ["shards"] = 1,
                    ["session_start_limit"] = new JsonObject
                        { ["total"] = 1000, ["remaining"] = 1000, ["reset_after"] = 0, ["max_concurrency"] = 1 }
                });
            case ("GET", ["voice", "regions"]):
                return Json(new JsonArray(new JsonObject
                    { ["id"] = "harness", ["name"] = "Harness", ["optimal"] = true, ["deprecated"] = false, ["custom"] = false }));
            case ("GET", ["users", "@me"]):
                return Json(UserJson(Bot));
            case ("GET", ["applications", "@me"] or ["oauth2", "applications", "@me"]):
                return Json(ApplicationJson());
            case ("GET", ["users", var userId]) when Users.Find(u => u.Id.ToString() == userId) is { } user:
                return Json(UserJson(user));
            case ("POST", ["users", "@me", "channels"]):
            {
                var body = await JsonNode.ParseAsync(request.Body);
                return Json(DirectChannelJson(ulong.Parse(body!["recipient_id"]!.ToString())));
            }
            case ("GET", ["guilds", var guildId, "members", var userId])
                when Guilds.Find(g => g.Id.ToString() == guildId)?.Members.Find(m => m.Id.ToString() == userId) is { } member:
                return Json(MemberJson(member, true));
            case ("GET", ["guilds", _, "members", _]):
                return Results.Json(new { message = "Unknown Member", code = 10007 }, statusCode: 404);
            case ("GET", ["channels", var channelId]):
            {
                var guild = Guilds.Find(g => g.Channels.ContainsKey(ulong.Parse(channelId)));
                return Json(guild is null
                    ? DirectChannelJson(ulong.Parse(channelId))
                    : ChannelJson(ulong.Parse(channelId), guild));
            }
            case ("POST", ["channels", var channelId, "typing"]):
                return Results.NoContent();
            case ("GET", ["channels", _, "messages", var messageId]):
                return _messages.TryGetValue(ulong.Parse(messageId), out var found)
                    ? Json(found.DeepClone())
                    : Results.Json(new { message = "Unknown Message", code = 10008 }, statusCode: 404);
            case ("POST", ["channels", var channelId, "messages"]):
                return await ReceiveMessageAsync(request, ulong.Parse(channelId));
            case ("PATCH", ["channels", _, "messages", var messageId]) when _messages.TryGetValue(ulong.Parse(messageId), out var old):
                return Json(old.DeepClone());
            case ("PUT", ["channels", var channelId, "messages", var messageId, "reactions", var emoji, "@me"]):
                Record(new BotAction("reaction", ulong.Parse(channelId), 0, ulong.Parse(messageId), Uri.UnescapeDataString(emoji), null, []));
                return Results.NoContent();
            case ("DELETE", ["channels", _, "messages", ..]):
                return Results.NoContent();
            default:
                UnknownCalls.Enqueue($"{request.Method} {path}");
                return Results.Json(new { message = "404: Not Found", code = 0 }, statusCode: 404);
        }
    }

    public IResult HandleCdn(HttpRequest request)
    {
        var path = request.Path.ToUriComponent();
        if (request.Query["hm"] != "signed" || !_cdn.TryGetValue(path, out var file))
        {
            return Results.Text("This content is no longer available.", statusCode: 404);
        }

        if (file.ClaimedLength is { } length)
        {
            return Results.Stream(stream => stream.WriteAsync(file.Content).AsTask(), "application/octet-stream", null).WithLength(length);
        }

        return Results.Bytes(file.Content);
    }

    private async Task<IResult> ReceiveMessageAsync(HttpRequest request, ulong channelId)
    {
        var files = new List<FakeAttachment>();
        JsonNode payload;
        if (request.HasFormContentType)
        {
            var form = await request.ReadFormAsync();
            payload = JsonNode.Parse(form["payload_json"].ToString())!;
            foreach (var file in form.Files)
            {
                using var copy = new MemoryStream();
                await file.CopyToAsync(copy);
                files.Add(new FakeAttachment(file.FileName, copy.ToArray()));
            }
        }
        else
        {
            payload = (await JsonNode.ParseAsync(request.Body))!;
        }

        var id = NewId();
        var text = payload["content"]?.ToString() ?? "";
        // Discord rejects these too.
        if (text.Length == 0 && files.Count == 0 && payload["embeds"] is not JsonArray { Count: > 0 })
        {
            return Results.Json(new { message = "Cannot send an empty message", code = 50006 }, statusCode: 400);
        }

        if (text.Length > 2000)
        {
            return Results.Json(new { message = "Invalid Form Body", code = 50035 }, statusCode: 400);
        }

        if ((payload["embeds"] as JsonArray ?? []).Any(e => !IsValidEmbed(e!)))
        {
            return Results.Json(new { message = "Invalid Form Body", code = 50035 }, statusCode: 400);
        }

        var replyTo = payload["message_reference"]?["message_id"]?.ToString();
        var message = MessageJson(id, channelId, Bot, text, []);
        message["embeds"] = payload["embeds"]?.DeepClone() ?? new JsonArray();
        _messages[id] = message;
        Record(new BotAction("message", channelId, id, replyTo is null ? null : ulong.Parse(replyTo), text, payload, files));
        return Json(message.DeepClone());
    }

    private static bool IsValidEmbed(JsonNode embed)
    {
        var title = embed["title"]?.ToString() ?? "";
        var description = embed["description"]?.ToString() ?? "";
        var fields = (embed["fields"] as JsonArray ?? []).Select(f => (Name: f!["name"]!.ToString(), Value: f["value"]!.ToString())).ToList();
        return title.Length <= 256 && description.Length <= 4096 && fields.Count <= 25 &&
               fields.All(f => f.Name.Length is > 0 and <= 256 && f.Value.Length is > 0 and <= 1024) &&
               title.Length + description.Length + fields.Sum(f => f.Name.Length + f.Value.Length) <= 6000;
    }

    private static IResult Json(JsonNode node) => Results.Text(node.ToJsonString(), "application/json");

    #endregion

    #region Gateway

    public async Task HandleGatewayAsync(WebSocket socket, Func<string, string, string, Task> onBotVoiceReady)
    {
        _gateway = socket;
        await SendAsync(socket, new JsonObject { ["op"] = 10, ["d"] = new JsonObject { ["heartbeat_interval"] = 20000 } });

        try
        {
            while (await WebSocketText.ReceiveAsync(socket) is { } text)
            {
                var message = JsonNode.Parse(text)!;
                var data = message["d"];
                switch ((int)message["op"]!)
                {
                    case 1:
                        await SendAsync(socket, new JsonObject { ["op"] = 11 });
                        break;
                    case 2:
                        Identifies++;
                        await SendReadyAsync();
                        break;
                    case 4:
                        await HandleBotVoiceStateAsync(data!, onBotVoiceReady);
                        break;
                    case 6:
                        if (RefuseNextResume)
                        {
                            RefuseNextResume = false;
                            await SendAsync(socket, new JsonObject { ["op"] = 9, ["d"] = false });
                            break;
                        }

                        Resumes++;
                        await DispatchAsync("RESUMED", new JsonObject());
                        break;
                    case 8:
                        await SendMembersAsync(data!);
                        break;
                }
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            // The connection was dropped, on purpose or because the bot stopped.
        }
    }

    private async Task SendReadyAsync()
    {
        await DispatchAsync("READY", new JsonObject
        {
            ["v"] = 10, ["user"] = UserJson(Bot), ["private_channels"] = new JsonArray(), ["session_id"] = "harness-session",
            ["resume_gateway_url"] = $"ws://{BaseUrl.Authority}/gateway", ["application"] = ApplicationJson(),
            ["guilds"] = new JsonArray(Guilds.Select(g =>
                (JsonNode)new JsonObject { ["id"] = g.Id.ToString(), ["unavailable"] = true }).ToArray())
        });
        foreach (var guild in Guilds)
        {
            await DispatchAsync("GUILD_CREATE", GuildJson(guild));
        }
    }

    private async Task SendMembersAsync(JsonNode request)
    {
        var guild = Guilds.First(g => g.Id.ToString() == request["guild_id"]!.ToString());
        await DispatchAsync("GUILD_MEMBERS_CHUNK", new JsonObject
        {
            ["guild_id"] = guild.Id.ToString(), ["chunk_index"] = 0, ["chunk_count"] = 1, ["nonce"] = request["nonce"]?.DeepClone(),
            ["members"] = new JsonArray(guild.Members.Select(m => (JsonNode)MemberJson(m, true)).ToArray())
        });
    }

    private async Task HandleBotVoiceStateAsync(JsonNode data, Func<string, string, string, Task> onBotVoiceReady)
    {
        var guild = Guilds.First(g => g.Id.ToString() == data["guild_id"]!.ToString());
        var channel = data["channel_id"]?.ToString();
        await Task.Delay(BotJoinDelay);
        await MoveAsync(Bot, guild, channel is null ? null : ulong.Parse(channel));
        if (channel is not null)
        {
            await DispatchAsync("VOICE_SERVER_UPDATE", new JsonObject
                { ["guild_id"] = guild.Id.ToString(), ["token"] = "harness-voice-token", ["endpoint"] = "voice.harness.test:443" });
            await onBotVoiceReady(guild.Id.ToString(), channel, "harness-voice-token");
        }
    }

    private async Task DispatchAsync(string name, JsonNode data)
    {
        if (_gateway is not { State: WebSocketState.Open } socket)
        {
            throw new InvalidOperationException($"Cannot send {name}: the bot is not connected to the fake gateway.");
        }

        await SendAsync(socket, new JsonObject
            { ["op"] = 0, ["t"] = name, ["s"] = Interlocked.Increment(ref _sequence), ["d"] = data });
    }

    private async Task SendAsync(WebSocket socket, JsonObject message)
    {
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

    #endregion

    #region JSON

    private static JsonObject UserJson(FakeUser user) => new()
    {
        ["id"] = user.Id.ToString(), ["username"] = user.Name, ["global_name"] = user.Name, ["discriminator"] = "0",
        ["avatar"] = null, ["bot"] = user.IsBot, ["flags"] = 0, ["public_flags"] = 0
    };

    private static JsonObject MemberJson(FakeUser user, bool includeUser)
    {
        var member = new JsonObject
        {
            ["roles"] = new JsonArray(), ["joined_at"] = Joined, ["deaf"] = false, ["mute"] = false, ["nick"] = null,
            ["avatar"] = null, ["flags"] = 0, ["pending"] = false
        };
        if (includeUser)
        {
            member["user"] = UserJson(user);
        }

        return member;
    }

    private static JsonObject ChannelJson(ulong id, FakeGuild guild) => new()
    {
        ["id"] = id.ToString(), ["guild_id"] = guild.Id.ToString(), ["name"] = guild.Channels[id].Name, ["type"] = guild.Channels[id].Type,
        ["position"] = 0, ["permission_overwrites"] = new JsonArray(), ["parent_id"] = null, ["nsfw"] = false,
        ["bitrate"] = 64000, ["user_limit"] = 0, ["last_message_id"] = null, ["rate_limit_per_user"] = 0
    };

    private JsonObject DirectChannelJson(ulong id) => new()
    {
        ["id"] = id.ToString(), ["type"] = 1, ["last_message_id"] = null,
        ["recipients"] = new JsonArray(Users.Where(u => u.Id == id).Select(u => (JsonNode)UserJson(u)).ToArray())
    };

    private static JsonObject VoiceStateJson(FakeUser user, FakeGuild guild, ulong? channelId, bool includeMember)
    {
        var state = new JsonObject
        {
            ["guild_id"] = guild.Id.ToString(), ["channel_id"] = channelId?.ToString(), ["user_id"] = user.Id.ToString(),
            ["session_id"] = $"voice-session-{user.Id}", ["deaf"] = false, ["mute"] = false, ["self_deaf"] = false,
            ["self_mute"] = false, ["self_video"] = false, ["suppress"] = false, ["request_to_speak_timestamp"] = null
        };
        if (includeMember)
        {
            state["member"] = MemberJson(user, true);
        }

        return state;
    }

    private static JsonObject GuildJson(FakeGuild guild) => new()
    {
        ["id"] = guild.Id.ToString(), ["name"] = guild.Name, ["owner_id"] = guild.Members[0].Id.ToString(), ["icon"] = null,
        ["splash"] = null, ["afk_channel_id"] = null, ["afk_timeout"] = 300, ["verification_level"] = 0,
        ["default_message_notifications"] = 0, ["explicit_content_filter"] = 0, ["mfa_level"] = 0, ["nsfw_level"] = 0,
        ["premium_tier"] = 0, ["premium_subscription_count"] = 0, ["preferred_locale"] = "tr", ["system_channel_id"] = null,
        ["system_channel_flags"] = 0, ["rules_channel_id"] = null, ["vanity_url_code"] = null, ["description"] = null,
        ["banner"] = null, ["features"] = new JsonArray(), ["emojis"] = new JsonArray(), ["stickers"] = new JsonArray(),
        ["joined_at"] = Joined, ["large"] = false, ["unavailable"] = false, ["member_count"] = guild.Members.Count,
        ["threads"] = new JsonArray(), ["presences"] = new JsonArray(), ["stage_instances"] = new JsonArray(),
        ["guild_scheduled_events"] = new JsonArray(),
        ["roles"] = new JsonArray(new JsonObject
        {
            ["id"] = guild.Id.ToString(), ["name"] = "@everyone", ["permissions"] = MemberPermissions, ["color"] = 0, ["hoist"] = false,
            ["position"] = 0, ["managed"] = false, ["mentionable"] = false, ["flags"] = 0
        }),
        ["channels"] = new JsonArray(guild.Channels.Keys.Select(id => (JsonNode)ChannelJson(id, guild)).ToArray()),
        ["members"] = new JsonArray(guild.Members.Select(m => (JsonNode)MemberJson(m, true)).ToArray()),
        ["voice_states"] = new JsonArray(guild.VoiceChannelOfUser.Select(v =>
            (JsonNode)VoiceStateJson(guild.Members.First(m => m.Id == v.Key), guild, v.Value, false)).ToArray())
    };

    private JsonObject ApplicationJson() => new()
    {
        ["id"] = Bot.Id.ToString(), ["name"] = "MedicBot", ["icon"] = null, ["description"] = "", ["bot_public"] = false,
        ["bot_require_code_grant"] = false, ["summary"] = "", ["verify_key"] = "0", ["flags"] = 0, ["team"] = null,
        ["owner"] = ApplicationOwner is null ? null : UserJson(ApplicationOwner)
    };

    private JsonObject MessageJson(ulong id, ulong channelId, FakeUser author, string text, JsonArray attachments)
    {
        var mentions = Users.Where(u => text.Contains($"<@{u.Id}>")).Select(u => (JsonNode)UserJson(u)).ToArray();
        return new JsonObject
        {
            ["id"] = id.ToString(), ["channel_id"] = channelId.ToString(), ["author"] = UserJson(author), ["content"] = text,
            ["timestamp"] = DateTimeOffset.UtcNow.ToString("o"), ["edited_timestamp"] = null, ["tts"] = false,
            ["mention_everyone"] = false, ["mentions"] = new JsonArray(mentions), ["mention_roles"] = new JsonArray(),
            ["attachments"] = attachments, ["embeds"] = new JsonArray(), ["pinned"] = false, ["type"] = 0, ["flags"] = 0
        };
    }

    #endregion
}

internal static class WebSocketText
{
    /// <summary>Reads one text message, or returns null when the other side closed the connection.</summary>
    public static async Task<string?> ReceiveAsync(WebSocket socket)
    {
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer, CancellationToken.None);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
                return null;
            }

            message.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
            {
                return Encoding.UTF8.GetString(message.ToArray());
            }
        }
    }
}
