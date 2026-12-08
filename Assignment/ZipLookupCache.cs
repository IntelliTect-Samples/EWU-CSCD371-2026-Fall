namespace Assignment;

public class ZipLookupCache(IZipLookup lookup)
{
    // TODO: Test that a null lookup throws an ArgumentNullException.
    private readonly IZipLookup _lookup = 
        lookup ?? throw new ArgumentNullException(nameof(lookup));

    private readonly Lock _lock = new();

    private readonly Dictionary<string, TaskCompletionSource<Location>> _cache = new();

    private int _hits;
    private int _misses;
    
    public int Hits => Volatile.Read(ref _hits);
    public int Misses => Volatile.Read(ref _misses);

    public async Task<Location> GetAsync(string zipCode, 
        CancellationToken cancellationToken = default)
    {
        // TODO: Test that a null zipCode throws an ArgumentNullException.
        // TODO: Test that a whitespace zipCode throws an ArgumentException.
        // NOTE: we are not validating that this is a valid zip code string,
        //       we are only validating that it is not null or whitespace.
        ArgumentException.ThrowIfNullOrWhiteSpace(zipCode);

        // TODO: Test that an already-canceled request does not make lookup call.
        cancellationToken.ThrowIfCancellationRequested();

        TaskCompletionSource<Location> entry;
        bool startLookup = false;

        // TODO: Test that overlapping requests for the same ZIP share one lookup.
        lock (_lock)
        {
            if (_cache.TryGetValue(zipCode, out TaskCompletionSource<Location>? existingEntry))
            {
                entry = existingEntry;
                Interlocked.Increment(ref _hits);
            }
            else
            {
                Interlocked.Increment(ref _misses);
                entry = new TaskCompletionSource<Location>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                _cache[zipCode] = entry;
                startLookup = true;
            }
        }

        // TODO: Test that different ZIPs can complete independently.
        if (startLookup)
        {
            _ = CompleteLookupAsync(zipCode, entry);
        }

        // TODO: Test that canceling one caller does not cancel other callers.
        // TODO: Test that the shared result can still be cached after a caller cancels.
        return await entry.Task.WaitAsync(cancellationToken);
    }
    
    private async Task CompleteLookupAsync(string zipCode, 
        TaskCompletionSource<Location> entry)
    {
        Task<Location>? lookupTask = null;

        try
        {
            lookupTask = _lookup.LookupAsync(zipCode);
            Location location = await lookupTask;

            // TODO: Test that all callers receive the lookup's location.
            entry.SetResult(location);
        }
        catch (OperationCanceledException exception)
            when (lookupTask is null || lookupTask.IsCanceled)
        {
            // TODO: Test that a canceled lookup is retried on the next request.
            // TODO: Test that a canceled lookup from one caller does not cancel the lookup for other callers.
            RemoveEntry(zipCode);
            entry.SetCanceled(exception.CancellationToken);
        }
        catch (Exception exception)
        {
            // TODO: Test that waiters receive the same exception instance.
            // TODO: Test both a faulted task and a synchronous throw.
            // TODO: Test that the next request retries after a failure.
            RemoveEntry(zipCode);
            entry.SetException(exception);
        }
    }

    private void RemoveEntry(string zipCode)
    {
        lock (_lock)
        {
            _cache.Remove(zipCode);
        }
    }
}