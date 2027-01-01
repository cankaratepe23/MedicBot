using NetCord.Logging;

namespace MedicBot.Listener;

/// <summary>
///     Passes on the warnings of the voice library. Some come with every packet, 50 times per second, so the same message is
///     written at most once every 10 seconds, with the number of times it came.
/// </summary>
internal sealed class VoiceLog(Action<string> write) : IVoiceLogger
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(10);

    private readonly Dictionary<string, (DateTime Written, int Count)> _messages = [];

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

    public void Log<TState>(LogLevel logLevel, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        var message = formatter(state, exception);
        int count;
        lock (_messages)
        {
            var (written, before) = _messages.GetValueOrDefault(message);
            count = before + 1;
            if (DateTime.UtcNow - written < Every)
            {
                _messages[message] = (written, count);
                return;
            }

            if (_messages.Count > 100)
            {
                _messages.Clear();
            }

            _messages[message] = (DateTime.UtcNow, 0);
        }

        write(count > 1 ? $"{message} ({count} times)" : message);
    }
}
