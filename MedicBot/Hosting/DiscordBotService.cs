using DSharpPlus;
using DSharpPlus.CommandsNext;
using DSharpPlus.Exceptions;
using DSharpPlus.Interactivity;
using MedicBot.EventHandler;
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
    private readonly IVoiceStateHandler _voiceStateHandler;

    public DiscordBotService(DiscordClient client, CommandsNextExtension commands, InteractivityExtension interactivity,
        IVoiceStateHandler voiceStateHandler)
    {
        _client = client;
        _voiceStateHandler = voiceStateHandler;
        Log.Information("CommandsNext ready with {CommandCount} commands; Interactivity ready",
            commands.RegisteredCommands.Count);
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // v4 retried by itself. Without this, a short Discord outage during a deploy ends the whole process.
        for (var attempt = 1;; attempt++)
        {
            try
            {
                // Only these two calls are retried: a second ConnectAsync would handle every event twice.
                await _client.InitializeAsync();
                await _client.GetGatewayInfoAsync();
                break;
            }
            catch (Exception e) when (attempt < 5 && e is ServerErrorException or HttpRequestException or TimeoutException)
            {
                var delay = TimeSpan.FromSeconds(5 * attempt);
                Log.Warning(e, "Could not connect to Discord, trying again in {Delay}", delay);
                await Task.Delay(delay, cancellationToken);
            }
        }

        await _client.ConnectAsync();
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            _voiceStateHandler.StopTracking();
        }
        catch (Exception e)
        {
            Log.Error(e, "Could not save the points of everyone in voice");
        }

        await _client.DisconnectAsync();
    }
}
