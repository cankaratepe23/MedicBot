using System.Collections.Concurrent;
using MedicBot.Voice;
using NetCord;
using NetCord.Gateway;
using NetCord.Gateway.Voice;
using NetCord.Gateway.WebSockets;

namespace MedicBot.Listener;

/// <summary>
///     The Discord side of the listener. It uses its own bot account, because an account can have only one voice connection
///     in a server, and MedicBot's connection belongs to Lavalink.
/// </summary>
public sealed class DiscordListener : IAsyncDisposable
{
    private static readonly TimeSpan JoinLimit = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan LeaveLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ReconnectLimit = TimeSpan.FromSeconds(15);

    private readonly GatewayClient _client;
    private readonly SpeechPipeline _pipeline;
    private readonly Action<ListenerEvent> _send;
    private readonly Action<string> _log;
    private readonly ConcurrentDictionary<ulong, Server> _servers = [];
    private volatile bool _isStopping;

    public DiscordListener(string token, string modelFolder, Action<ListenerEvent> send, Action<string> log)
    {
        _send = send;
        _log = log;
        DaveLibrary.LoadFrom(modelFolder);
        _pipeline = new SpeechPipeline(modelFolder, send);
        _client = new GatewayClient(new BotToken(token), new GatewayClientConfiguration
        {
            Intents = GatewayIntents.Guilds | GatewayIntents.GuildVoiceStates
        });
        _client.Ready += ready =>
        {
            _send(new ListenerReady(ready.User.Id));
            return default;
        };
        _client.VoiceStateUpdate += OnVoiceStateAsync;
        _client.Disconnect += args =>
        {
            if (!args.Reconnect && !_isStopping)
            {
                _failed.TrySetException(new InvalidOperationException($"Discord closed the connection: {args.CloseStatus} {args.CloseStatusDescription}"));
            }

            return default;
        };
        _pipeline.Failed.ContinueWith(task => _failed.TrySetException(task.Exception!.InnerExceptions), TaskContinuationOptions.OnlyOnFaulted);
    }

    private readonly TaskCompletionSource _failed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Fails when the listener cannot go on. Then the program must end, and MedicBot starts it again.</summary>
    public Task Failed => _failed.Task;

    public async Task StartAsync() => await _client.StartAsync();

    /// <summary>Joins, moves, or only changes the people to listen to. Answers with an event, whatever happens.</summary>
    public async Task JoinAsync(JoinRequest request)
    {
        var server = _servers.GetOrAdd(request.GuildId, _ => new Server());
        server.Speakers = [..request.Speakers];
        server.Wanted = request;
        await server.Lock.WaitAsync();
        try
        {
            if (server.Wanted != request)
            {
                // A newer request is waiting, and it answers.
                return;
            }

            if (server.Voice?.ChannelId != request.ChannelId)
            {
                await CloseAsync(server);
                await ConnectAsync(server, request);
            }

            _send(new ListenerJoined(request.GuildId, request.ChannelId));
        }
        catch (Exception e)
        {
            _log($"Could not join: {e.GetType().Name}: {e.Message}");
            await CloseAsync(server);
            await LeaveChannelAsync(request.GuildId);
            _send(new ListenerLeft(request.GuildId, "could not join", false));
        }
        finally
        {
            server.Lock.Release();
        }
    }

    public async Task LeaveAsync(ulong guildId, string reason = "asked to leave")
    {
        var server = _servers.GetOrAdd(guildId, _ => new Server());
        // At once, also when a slow join is going on.
        server.Speakers = [];
        server.Wanted = null;
        await server.Lock.WaitAsync();
        try
        {
            if (server.Wanted is not null)
            {
                return;
            }

            await CloseAsync(server);
            await LeaveChannelAsync(guildId);
            _send(new ListenerLeft(guildId, reason, true));
        }
        finally
        {
            server.Lock.Release();
        }
    }

    /// <summary>The voice connection, for tests that also speak.</summary>
    public VoiceClient? GetVoice(ulong guildId) => _servers.GetValueOrDefault(guildId)?.Voice;

    private async Task ConnectAsync(Server server, JoinRequest request)
    {
        using var limit = new CancellationTokenSource(JoinLimit);
        // Not deafened: Discord sends no sound to a deafened account.
        var voice = await _client.JoinVoiceChannelAsync(request.GuildId, request.ChannelId, new VoiceClientConfiguration
        {
            UdpConnectionProvider = new ListenerSocket.Provider(),
            Logger = new VoiceLog(_log)
        }, cancellationToken: limit.Token);
        server.Voice = voice;
        voice.VoiceReceive += args =>
        {
            if (voice.Cache.SsrcUsers.TryGetValue(args.Ssrc, out var user) && server.Voice == voice && server.Speakers.Contains(user))
            {
                _pipeline.AddPacket(request.GuildId, user, args.Frame, args.SequenceNumber);
            }

            return default;
        };

        // Starting only opens the connection. Sound comes after "ready", and if that fails there is only a "close".
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        voice.Ready += () =>
        {
            ready.TrySetResult();
            return default;
        };
        voice.Disconnect += args =>
        {
            ready.TrySetException(new IOException($"The voice connection was closed: {args.CloseStatus} {args.CloseStatusDescription}"));
            _ = CheckConnectionAsync(server, voice, request.GuildId, args.Reconnect ? ReconnectLimit : TimeSpan.Zero);
            return default;
        };
        voice.Close += () =>
        {
            ready.TrySetException(new IOException("The voice connection failed."));
            _ = CheckConnectionAsync(server, voice, request.GuildId, ReconnectLimit);
            return default;
        };
        await voice.StartAsync(limit.Token);
        await ready.Task.WaitAsync(limit.Token);
    }

    // The library tries the same voice server again without end, and tells nobody. A new join can get another server.
    private async Task CheckConnectionAsync(Server server, VoiceClient voice, ulong guildId, TimeSpan limit)
    {
        // Never inside the library's own event.
        await Task.Yield();
        await Task.Delay(limit);
        if (limit == TimeSpan.Zero || voice.Status != WebSocketStatus.Ready)
        {
            await LoseAsync(server, voice, guildId, "connection closed");
        }
    }

    private async Task LoseAsync(Server server, VoiceClient voice, ulong guildId, string reason)
    {
        await server.Lock.WaitAsync();
        try
        {
            if (server.Voice == voice && !_isStopping)
            {
                await CloseAsync(server);
                await LeaveChannelAsync(guildId);
                _send(new ListenerLeft(guildId, reason, false));
            }
        }
        finally
        {
            server.Lock.Release();
        }
    }

    // Somebody can move or disconnect the listener by hand. Follow the bot's wish again only when it asks again.
    private ValueTask OnVoiceStateAsync(VoiceState state)
    {
        if (state.UserId == _client.Id && _servers.TryGetValue(state.GuildId, out var server) && server.Lock.CurrentCount > 0 &&
            server.Voice is { } voice && state.ChannelId != voice.ChannelId)
        {
            _ = LoseAsync(server, voice, state.GuildId, "moved or disconnected by somebody");
        }

        return default;
    }

    private async Task CloseAsync(Server server)
    {
        if (server.Voice is not { } voice)
        {
            return;
        }

        server.Voice = null;
        try
        {
            if (voice.Status != WebSocketStatus.Disconnected)
            {
                using var limit = new CancellationTokenSource(LeaveLimit);
                await voice.CloseAsync(cancellationToken: limit.Token);
            }
        }
        catch (Exception e)
        {
            _log($"Closing the voice connection failed: {e.GetType().Name}: {e.Message}");
        }

        voice.Dispose();
    }

    // Always, also without a voice connection: after a failed join the account can already be in the channel.
    private async Task LeaveChannelAsync(ulong guildId)
    {
        try
        {
            using var limit = new CancellationTokenSource(LeaveLimit);
            await _client.UpdateVoiceStateAsync(new VoiceStateProperties(guildId, null), cancellationToken: limit.Token);
        }
        catch (Exception e)
        {
            _log($"Leaving the channel failed: {e.GetType().Name}: {e.Message}");
        }
    }

    public async ValueTask DisposeAsync()
    {
        _isStopping = true;
        await Task.WhenAll(_servers.Where(s => s.Value.Voice is not null).Select(s => LeaveAsync(s.Key, "stopping")));
        try
        {
            await _client.CloseAsync();
        }
        catch (InvalidOperationException)
        {
            // It was not connected.
        }

        _client.Dispose();
        await _pipeline.DisposeAsync();
    }

    private sealed class Server
    {
        /// <summary>Only one join or leave at a time for a server. Other servers do not wait.</summary>
        public SemaphoreSlim Lock { get; } = new(1);

        public volatile HashSet<ulong> Speakers = [];
        public volatile JoinRequest? Wanted;
        public volatile VoiceClient? Voice;
    }
}
