using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace MedicBot.Harness;

/// <summary>
///     Stands in for MedicBot.Listener. The bot starts the harness again as its listener, and that process only passes the
///     lines on: requests to the harness, and events from it.
/// </summary>
public sealed class FakeListener
{
    public const string Argument = "--fake-listener";
    public const string Token = "listener-token";

    private Channel<string> _events = Channel.CreateUnbounded<string>();

    /// <summary>The channel the bot wants the listener to be in.</summary>
    public ulong? Joined { get; private set; }

    public string[] Speakers { get; private set; } = [];
    public string? ReceivedToken { get; private set; }
    /// <summary>The next request to join fails.</summary>
    public bool RefuseNextJoin { get; set; }

    public int Leaves { get; private set; }

    public string[] Secrets { get; private set; } = [];

    /// <summary>A person says something, and the real listener would have recognized this.</summary>
    public async Task HearAsync(FakeGuild guild, FakeUser user, string text)
    {
        StartSpeaking(guild, user);
        await Task.Delay(100);
        Send(new JsonObject { ["type"] = "heard", ["GuildId"] = guild.Id, ["UserId"] = user.Id, ["Text"] = text, ["AudioMilliseconds"] = 1000, ["WaitMilliseconds"] = 40 });
    }

    public void StartSpeaking(FakeGuild guild, FakeUser user) =>
        Send(new JsonObject { ["type"] = "speaking", ["GuildId"] = guild.Id, ["UserId"] = user.Id });

    public void Crash()
    {
        Joined = null;
        _events.Writer.Complete();
    }

    private void Send(JsonObject e) => _events.Writer.TryWrite(e.ToJsonString());

    public async Task HandleRequestAsync(HttpRequest request)
    {
        var body = JsonNode.Parse(await new StreamReader(request.Body).ReadToEndAsync())!;
        switch ((string)body["type"]!)
        {
            case "secrets":
                Secrets = body["Names"]!.AsArray().Select(n => (string)n!).ToArray();
                break;
            case "start":
                ReceivedToken = (string)body["Token"]!;
                break;
            case "join" when RefuseNextJoin:
                RefuseNextJoin = false;
                Send(new JsonObject { ["type"] = "left", ["GuildId"] = (ulong)body["GuildId"]!, ["Reason"] = "could not join", ["WasAsked"] = false });
                break;
            case "join":
                Speakers = body["Speakers"]!.AsArray().Select(s => s!.ToString()).ToArray();
                Joined = (ulong)body["ChannelId"]!;
                Send(new JsonObject { ["type"] = "joined", ["GuildId"] = (ulong)body["GuildId"]!, ["ChannelId"] = Joined });
                break;
            case "leave":
                Joined = null;
                Leaves++;
                Send(new JsonObject { ["type"] = "left", ["GuildId"] = (ulong)body["GuildId"]!, ["Reason"] = "asked to leave", ["WasAsked"] = true });
                break;
        }
    }

    public async Task SendEventsAsync(HttpContext context)
    {
        var events = _events = Channel.CreateUnbounded<string>();
        await context.Response.Body.FlushAsync();
        try
        {
            await foreach (var e in events.Reader.ReadAllAsync(context.RequestAborted))
            {
                await context.Response.WriteAsync(e + "\n");
                await context.Response.Body.FlushAsync();
            }
        }
        catch (OperationCanceledException)
        {
            // The listener process ended.
        }
    }

    /// <summary>The other side, in the process that the bot starts.</summary>
    public static async Task<int> RunAsync(Uri harness)
    {
        using var http = new HttpClient { BaseAddress = harness, Timeout = Timeout.InfiniteTimeSpan };
        var names = Environment.GetEnvironmentVariables().Keys.Cast<string>()
            .Where(n => new[] { "MedicBot", "Token", "Secret", "MongoDb" }.Any(part => n.Contains(part, StringComparison.OrdinalIgnoreCase)));
        await http.PostAsync("listener", new StringContent(new JsonObject { ["type"] = "secrets", ["Names"] = new JsonArray(names.Select(n => (JsonNode)n).ToArray()) }.ToJsonString()));
        using var events = new StreamReader(await http.GetStreamAsync("listener"), Encoding.UTF8);
        var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        _ = Task.Run(async () =>
        {
            while (await events.ReadLineAsync() is { } line)
            {
                await output.WriteLineAsync(line);
            }

            // The harness closed the connection: pretend to crash.
            Environment.Exit(134);
        });
        var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        while (await input.ReadLineAsync() is { } line)
        {
            using var response = await http.PostAsync("listener", new StringContent(line));
            if (!response.IsSuccessStatusCode)
            {
                Console.Error.WriteLine($"The harness answered {response.StatusCode}");
            }
        }

        return 0;
    }
}
