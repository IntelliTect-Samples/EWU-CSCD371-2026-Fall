namespace Assignment;

public sealed class ZipLookupCache : IZipCache, IDisposable
{
    private readonly IZipLookup _Lookup;
    private readonly Lock _Lock = new();
    private readonly Dictionary<string, Task<Location>> _Entries = new();
    private readonly SemaphoreSlim _Slots;
    private readonly CancellationTokenSource _Shutdown = new();
    private readonly CancellationToken _ShutdownToken;
    private bool _Disposed;
    private int _Pending;
    private int _Hits;
    private int _Misses;

    public ZipLookupCache(IZipLookup lookup, int maxConcurrentLookups = int.MaxValue)
    {
        _Lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxConcurrentLookups);
        _Slots = new(maxConcurrentLookups, maxConcurrentLookups);
        _ShutdownToken = _Shutdown.Token;
    }

    public int Hits => Volatile.Read(ref _Hits);
    public int Misses => Volatile.Read(ref _Misses);

    public Task<Location> GetAsync(string zipCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipCode);

        // An already-canceled request must not start a lookup or count in the statistics.
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<Location>(cancellationToken);
        }

        TaskCompletionSource<Location> promise;
        lock (_Lock)
        {
            ObjectDisposedException.ThrowIf(_Disposed, this);

            if (_Entries.TryGetValue(zipCode, out Task<Location>? existing))
            {
                Interlocked.Increment(ref _Hits);
                // WaitAsync cancels only this caller's wait, not the shared lookup.
                return existing.WaitAsync(cancellationToken);
            }

            Interlocked.Increment(ref _Misses);
            promise = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _Entries[zipCode] = promise.Task;
            _Pending++;
        }

        _ = RunLookupAsync(zipCode, promise);
        return promise.Task.WaitAsync(cancellationToken);
    }

    /// <summary>
    /// Fails lookups still waiting for a slot. Lookups already running are left to finish.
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
        }

        _Shutdown.Cancel();
        _Shutdown.Dispose();

        lock (_Lock)
        {
            DisposeSlotsIfIdle();
        }
    }

    // Disposing the semaphore while a lookup is still using it would leave that lookup hanging,
    // so the last pending lookup disposes it instead. Call only while holding _Lock.
    private void DisposeSlotsIfIdle()
    {
        if (_Disposed && _Pending == 0)
        {
            _Slots.Dispose();
        }
    }

    private async Task RunLookupAsync(string zipCode, TaskCompletionSource<Location> promise)
    {
        try
        {
            Location result = await LookupWithSlotAsync(zipCode);
            promise.SetResult(result);
        }
        catch (Exception ex)
        {
            lock (_Lock)
            {
                _Entries.Remove(zipCode);
            }

            promise.SetException(ex);
        }
    }

    private async Task<Location> LookupWithSlotAsync(string zipCode)
    {
        bool acquired = false;
        try
        {
            await _Slots.WaitAsync(_ShutdownToken);
            acquired = true;
            return await _Lookup.LookupAsync(zipCode);
        }
        catch (OperationCanceledException) when (!acquired)
        {
            throw new ObjectDisposedException(nameof(ZipLookupCache));
        }
        finally
        {
            lock (_Lock)
            {
                // After Dispose, don't hand the slot to a queued lookup.
                if (acquired && !_Disposed)
                {
                    _Slots.Release();
                }

                _Pending--;
                DisposeSlotsIfIdle();
            }
        }
    }
}
