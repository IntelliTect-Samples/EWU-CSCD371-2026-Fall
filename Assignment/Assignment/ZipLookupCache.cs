namespace Assignment;

public sealed class ZipLookupCache(IZipLookup lookup)
{
    private readonly IZipLookup _Lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
    private readonly Lock _Lock = new();
    private readonly Dictionary<string, Task<Location>> _Entries = new();
    private int _Hits;
    private int _Misses;

    public int Hits => Volatile.Read(ref _Hits);
    public int Misses => Volatile.Read(ref _Misses);

    public Task<Location> GetAsync(string zipCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipCode);

        TaskCompletionSource<Location> promise;
        lock (_Lock)
        {
            if (_Entries.TryGetValue(zipCode, out Task<Location>? existing))
            {
                Interlocked.Increment(ref _Hits);
                return existing;
            }

            Interlocked.Increment(ref _Misses);
            promise = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _Entries[zipCode] = promise.Task;
        }

        _ = RunLookupAsync(zipCode, promise);
        return promise.Task;
    }

    private async Task RunLookupAsync(string zipCode, TaskCompletionSource<Location> promise)
    {
        try
        {
            Location result = await _Lookup.LookupAsync(zipCode);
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
}
