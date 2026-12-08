namespace Assignment;

public sealed class ZipLookupCache
{
    private readonly IZipLookup _lookup;

    private readonly Lock _lock = new();

    private readonly Dictionary<string, TaskCompletionSource<Location>>
        _cache = [];

    private int _hits;
    private int _misses;

    public ZipLookupCache(IZipLookup lookup)
    {
        _lookup = lookup
            ?? throw new ArgumentNullException(nameof(lookup));
    }

    public int Hits => _hits;

    public int Misses => _misses;

    public async Task<Location> GetAsync(
        string zipCode,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipCode);

        cancellationToken.ThrowIfCancellationRequested();

        TaskCompletionSource<Location> tcs;
        bool startLookup = false;

        lock (_lock)
        {
            if (_cache.TryGetValue(zipCode, out tcs!))
            {
                Interlocked.Increment(ref _hits);
            }
            else
            {
                tcs = new TaskCompletionSource<Location>(
                    TaskCreationOptions.RunContinuationsAsynchronously);

                _cache[zipCode] = tcs;

                Interlocked.Increment(ref _misses);

                startLookup = true;
            }
        }

        if (startLookup)
        {
            _ = CompleteLookupAsync(zipCode, tcs);
        }

        return await tcs.Task.WaitAsync(cancellationToken);
    }

    private async Task CompleteLookupAsync(
        string zipCode,
        TaskCompletionSource<Location> tcs)
    {
        try
        {
            Task<Location> lookupTask =
                _lookup.LookupAsync(zipCode);

            Location location =
                await lookupTask.ConfigureAwait(false);

            tcs.TrySetResult(location);
        }
        catch (OperationCanceledException ex)
        {
            lock (_lock)
            {
                _cache.Remove(zipCode);
            }

            tcs.TrySetException(ex);
        }
        catch (Exception ex)
        {
            lock (_lock)
            {
                _cache.Remove(zipCode);
            }

            tcs.TrySetException(ex);
        }
    }
}