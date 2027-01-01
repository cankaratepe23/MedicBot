using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;

namespace MedicBot.Harness;

/// <summary>An open web page: receives what the bot sends to all of them.</summary>
public sealed class HubListener : IAsyncDisposable
{
    private const char EndOfMessage = '\u001e';

    private readonly ClientWebSocket _socket = new();
    private readonly ConcurrentQueue<string> _received = new();
    private Task _reading = Task.CompletedTask;

    public static async Task<HubListener> ConnectAsync(World world)
    {
        var listener = new HubListener();
        await listener._socket.ConnectAsync(new UriBuilder(world.Bot.Url) { Scheme = "ws", Path = "/PlaybackHub" }.Uri, CancellationToken.None);
        await listener._socket.SendAsync(Encoding.UTF8.GetBytes("""{"protocol":"json","version":1}""" + EndOfMessage),
            WebSocketMessageType.Text, true, CancellationToken.None);
        Check.Equal("{}" + EndOfMessage, await WebSocketText.ReceiveAsync(listener._socket), "Answer of the hub");
        listener._reading = listener.ReadAsync();
        return listener;
    }

    public int Count(string target) => _received.Count(t => t == target);

    /// <summary>Checks that an operation tells open pages once that the tracks changed, and not more often.</summary>
    public async Task ExpectOneChangeAsync(string what, Func<Task> operation)
    {
        var before = Count("ReceiveTracksChanged");
        await operation();
        await Wait.UntilAsync($"open pages to hear about {what}", () => Count("ReceiveTracksChanged") > before);
        await Task.Delay(200);
        Check.Equal(before + 1, Count("ReceiveTracksChanged"), $"Times that open pages heard about {what}");
    }

    private async Task ReadAsync()
    {
        try
        {
            while (await WebSocketText.ReceiveAsync(_socket) is { } text)
            {
                foreach (var message in text.Split(EndOfMessage, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (JsonNode.Parse(message)!["target"] is { } target)
                    {
                        _received.Enqueue(target.ToString());
                    }
                }
            }
        }
        catch (WebSocketException)
        {
            // Closed by DisposeAsync.
        }
    }

    public async ValueTask DisposeAsync()
    {
        _socket.Abort();
        await _reading.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _socket.Dispose();
    }
}
