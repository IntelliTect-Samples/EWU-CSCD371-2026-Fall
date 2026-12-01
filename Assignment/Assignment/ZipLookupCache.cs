namespace Assignment;

public sealed class ZipLookupCache(IZipLookup lookup)
{
    private readonly IZipLookup _Lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
    private readonly Lock _Lock = new();
    private readonly Dictionary<string, Task<Location>> _Entries = new();

    public Task<Location> GetAsync(string zipCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipCode);

        TaskCompletionSource<Location> promise;
        lock (_Lock)
        {
            if (_Entries.TryGetValue(zipCode, out Task<Location>? existing))
            {
                return existing;
            }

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
            promise.SetException(ex);
            lock (_Lock)
            {
                _Entries.Remove(zipCode);
            }
        }
    }
}
