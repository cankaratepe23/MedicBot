using System.Text;
using System.Text.Json;
using MedicBot.Listener;
using MedicBot.Voice;

// Started by MedicBot. Requests come in through standard input and events go out through standard output, one JSON object
// per line. Everything else goes to standard error, which MedicBot writes to its log. Never write recognized speech there.
var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);

void Send(ListenerEvent e)
{
    lock (output)
    {
        output.WriteLine(JsonSerializer.Serialize(e));
    }
}

if (Read(await input.ReadLineAsync()) is not StartRequest start)
{
    Console.Error.WriteLine("This program is started by MedicBot. The first line must be a start request.");
    return 2;
}

DiscordListener listener;
try
{
    listener = new DiscordListener(start.Token, start.ModelFolder, Send, Console.Error.WriteLine);
    await listener.StartAsync();
}
catch (Exception e)
{
    // MedicBot tries again after a while.
    Console.Error.WriteLine($"Could not start: {e.GetType().Name}: {e.Message}");
    return 1;
}

_ = listener.Failed.ContinueWith(task =>
{
    Console.Error.WriteLine($"Stopping, because something failed: {task.Exception!.InnerException!.GetType().Name}: {task.Exception.InnerException.Message}");
    Environment.Exit(1);
}, TaskContinuationOptions.OnlyOnFaulted);

// The input ends when MedicBot stops, also when it crashes.
while (await input.ReadLineAsync() is { } line)
{
    // Not waiting for the answer: a slow join must not hold up a request to leave.
    switch (Read(line))
    {
        case JoinRequest join: _ = listener.JoinAsync(join); break;
        case LeaveRequest leave: _ = listener.LeaveAsync(leave.GuildId); break;
    }
}

await listener.DisposeAsync();
return 0;

static ListenerRequest? Read(string? line) => string.IsNullOrWhiteSpace(line) ? null : JsonSerializer.Deserialize<ListenerRequest>(line);
