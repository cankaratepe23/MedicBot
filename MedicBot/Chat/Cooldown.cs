namespace MedicBot.Chat;

/// <summary>Allows something once per key in a given time.</summary>
internal sealed class Cooldown<TKey>(TimeSpan length, TimeProvider timeProvider) where TKey : notnull
{
    private const int CleanUpFrom = 1000;
    private readonly Dictionary<TKey, DateTimeOffset> _lastUses = [];

    public bool TryUse(TKey key)
    {
        var now = timeProvider.GetUtcNow();
        lock (_lastUses)
        {
            if (_lastUses.TryGetValue(key, out var last) && IsActive(last, now))
            {
                return false;
            }

            if (_lastUses.Count >= CleanUpFrom)
            {
                foreach (var old in _lastUses.Where(use => !IsActive(use.Value, now)).Select(use => use.Key).ToArray())
                {
                    _lastUses.Remove(old);
                }
            }

            _lastUses[key] = now;
            return true;
        }
    }

    // A last use in the future means that the clock was set back.
    private bool IsActive(DateTimeOffset last, DateTimeOffset now) => now >= last && now - last < length;
}
