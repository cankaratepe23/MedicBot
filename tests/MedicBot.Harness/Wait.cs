using System.Diagnostics;

namespace MedicBot.Harness;

public sealed class CheckFailedException(string message) : Exception(message);

public static class Wait
{
    public static async Task UntilAsync(string what, TimeSpan timeout, Func<Task<bool>> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!await condition())
        {
            if (watch.Elapsed > timeout)
            {
                throw new CheckFailedException($"Waited {timeout.TotalSeconds:0.#} s for {what}, but it did not happen.");
            }

            await Task.Delay(25);
        }
    }

    public static Task UntilAsync(string what, Func<bool> condition, double seconds = 5)
    {
        return UntilAsync(what, TimeSpan.FromSeconds(seconds), () => Task.FromResult(condition()));
    }
}

public static class Check
{
    public static void That(bool condition, string message)
    {
        if (!condition)
        {
            throw new CheckFailedException(message);
        }
    }

    public static void Equal<T>(T expected, T actual, string what)
    {
        That(EqualityComparer<T>.Default.Equals(expected, actual), $"{what}: expected '{expected}', got '{actual}'.");
    }

    public static void Contains(string expected, string actual, string what)
    {
        That(actual.Contains(expected, StringComparison.Ordinal), $"{what}: expected it to contain '{expected}', got '{actual}'.");
    }
}
