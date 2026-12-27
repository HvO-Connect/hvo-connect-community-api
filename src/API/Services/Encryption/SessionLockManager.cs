using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace API.Services.Encryption;

public sealed class SessionLockManager
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();

    public async Task<IDisposable> AcquireAsync(string key, CancellationToken cancellationToken = default)
    {
        var sem = _locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await sem.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Releaser(sem, this);
    }

    private void Release(SemaphoreSlim sem)
    {
        try
        {
            sem.Release();
        }
        catch { /* Already released */ }

        // The lock stays in the dictionary, because another request may be about to use it.
    }

    private sealed class Releaser : IDisposable
    {
        private readonly SemaphoreSlim _sem;
        private readonly SessionLockManager _parent;
        private bool _disposed;

        public Releaser(SemaphoreSlim sem, SessionLockManager parent)
        {
            _sem = sem;
            _parent = parent;
            _disposed = false;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _parent.Release(_sem);
        }
    }
}
