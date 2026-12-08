namespace Assignment;

/// <summary>
/// Calls an <see cref="IZipLookup"/> on behalf of a cache, optionally limiting how many lookups
/// may be in flight at once with a <see cref="SemaphoreSlim"/>. Shared by both cache
/// implementations so the limit and its disposal logic live in one place.
/// </summary>
internal sealed class LookupRunner : IDisposable
{
    private readonly SemaphoreSlim? _Throttle;

    // Guards _ActiveLookups and writes to _Disposed, so the semaphore is disposed only after the
    // last lookup that might wait on or release it has finished. Only taken when a limit is set.
    private readonly Lock _Lock = new();
    private int _ActiveLookups;
    private volatile bool _Disposed;

    /// <summary>Creates a runner with no limit on concurrent lookups.</summary>
    public LookupRunner()
    {
    }

    /// <summary>Creates a runner that allows at most <paramref name="maxConcurrentLookups"/> lookups in flight.</summary>
    public LookupRunner(int maxConcurrentLookups)
    {
        _Throttle = new SemaphoreSlim(maxConcurrentLookups, maxConcurrentLookups);
    }

    /// <summary>True once <see cref="Dispose"/> has been called.</summary>
    public bool IsDisposed => _Disposed;

    /// <summary>
    /// Runs the lookup. No caller's token is passed, because the lookup is shared. Because this
    /// method is async, a lookup that throws before returning a task still produces a faulted task.
    /// </summary>
    public async Task<Location> RunAsync(IZipLookup lookup, string zipCode)
    {
        if (_Throttle is null)
        {
            return await lookup.LookupAsync(zipCode, CancellationToken.None).ConfigureAwait(false);
        }

        lock (_Lock)
        {
            ObjectDisposedException.ThrowIf(_Disposed, this);
            _ActiveLookups++;
        }

        try
        {
            await _Throttle.WaitAsync().ConfigureAwait(false);
            try
            {
                return await lookup.LookupAsync(zipCode, CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                _Throttle.Release();
            }
        }
        finally
        {
            lock (_Lock)
            {
                _ActiveLookups--;
                if (_Disposed && _ActiveLookups == 0)
                {
                    _Throttle.Dispose();
                }
            }
        }
    }

    /// <summary>
    /// Marks the runner disposed. Lookups already running or queued still complete; the semaphore
    /// is disposed when the last one finishes. Safe to call more than once.
    /// </summary>
    public void Dispose()
    {
        lock (_Lock)
        {
            if (_Disposed)
            {
                return;
            }

            _Disposed = true;
            if (_ActiveLookups == 0)
            {
                _Throttle?.Dispose();
            }
        }
    }
}
