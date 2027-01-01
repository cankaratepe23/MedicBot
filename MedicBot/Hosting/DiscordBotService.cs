using DSharpPlus;
using DSharpPlus.CommandsNext;
using DSharpPlus.Interactivity;
using Serilog;

namespace MedicBot.Hosting;

/// <summary>
///     Connects the Discord client when the host starts and disconnects it when the host stops.
/// </summary>
/// <remarks>
///     CommandsNext and Interactivity are created lazily by DI on first use. Injecting them here creates them, and
///     registers the commands, before the client connects, so a setup error shows up at startup instead of on the
///     first message.
/// </remarks>
public sealed class DiscordBotService : IHostedService
{
    private readonly DiscordClient _client;

    public DiscordBotService(DiscordClient client, CommandsNextExtension commands, InteractivityExtension interactivity)
    {
        _client = client;
        Log.Information("CommandsNext ready with {CommandCount} commands; Interactivity ready",
            commands.RegisteredCommands.Count);
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _client.ConnectAsync();
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _client.DisconnectAsync();
    }
}
