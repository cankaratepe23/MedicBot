using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Executors;

namespace MedicBot.Hosting;

/// <summary>Runs every command on its own task.</summary>
/// <remarks>
///     The v5 default runs commands on the gateway loop until they first wait for something, so one slow database query
///     would stop the bot from receiving anything. The v4 default has a fixed number of workers, and a command that
///     waits for a reply or shows pages holds one for 15 seconds, so a few of them stop all other commands.
/// </remarks>
public sealed class TaskCommandExecutor : ICommandExecutor
{
    public Task ExecuteAsync(CommandContext ctx)
    {
        // Errors reach CommandErrored, so nothing is lost by not awaiting this.
        _ = Task.Run(() => ctx.CommandsNext.ExecuteCommandAsync(ctx));
        return Task.CompletedTask;
    }

    public void Dispose()
    {
    }
}
