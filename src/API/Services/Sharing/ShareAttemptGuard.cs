namespace API.Services.Sharing;

// Locks an id for some time after too many wrong codes, even if the id does not exist.
// The lock is never permanent, otherwise anyone could lock the shares of others. With several servers, each one
// counts on its own.
public sealed class ShareAttemptGuard
{
    private const int MaxTrackedKeys = 20_000;

    private readonly object _lock = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    private sealed class Entry
    {
        public int Failures;
        public DateTimeOffset WindowStart;
        public DateTimeOffset? LockedUntil;
    }

    public bool IsLocked(string key, DateTimeOffset now)
    {
        lock (_lock)
        {
            return _entries.TryGetValue(key, out var e) && e.LockedUntil is { } until && until > now;
        }
    }

    // True if the id is now locked
    public bool RegisterFailure(string key, int maxFailures, TimeSpan lockout, DateTimeOffset now)
    {
        lock (_lock)
        {
            if (_entries.Count > MaxTrackedKeys)
                Prune(now, lockout);

            if (!_entries.TryGetValue(key, out var e))
            {
                e = new Entry { WindowStart = now };
                _entries[key] = e;
            }

            if (now - e.WindowStart > lockout)
            {
                e.Failures = 0;
                e.WindowStart = now;
            }

            e.Failures++;
            if (e.Failures < maxFailures)
                return false;

            e.LockedUntil = now + lockout;
            e.Failures = 0;
            e.WindowStart = now;
            return true;
        }
    }

    public void Reset(string key)
    {
        lock (_lock)
        {
            _entries.Remove(key);
        }
    }

    private void Prune(DateTimeOffset now, TimeSpan window)
    {
        var stale = _entries
            .Where(kv => (kv.Value.LockedUntil is null || kv.Value.LockedUntil <= now) && now - kv.Value.WindowStart > window)
            .Select(kv => kv.Key)
            .ToList();
        foreach (var k in stale)
            _entries.Remove(k);
    }
}
