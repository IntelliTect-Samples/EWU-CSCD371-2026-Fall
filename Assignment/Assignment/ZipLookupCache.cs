namespace Assignment;

public class ZipLookupCache(IZipLookup lookup) : IZipLookupCache
{
    private readonly IZipLookup _Lookup =
        lookup ?? throw new ArgumentNullException(nameof(lookup));

    private readonly Dictionary<string, Task<Location>> _Cache = [];
    private readonly Lock _Lock = new();

    private int _Hits;
    private int _Misses;

    public int Hits => Volatile.Read(ref _Hits);
    public int Misses => Volatile.Read(ref _Misses);

    public async Task<Location> GetAsync(
        string zipCode,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipCode);
        cancellationToken.ThrowIfCancellationRequested();

        Task<Location> task;
        TaskCompletionSource<Location>? source = null;

        lock (_Lock)
        {
            if (_Cache.TryGetValue(zipCode, out Task<Location>? existing))
            {
                Interlocked.Increment(ref _Hits);
                task = existing;
            }
            else
            {
                Interlocked.Increment(ref _Misses);

                source = new(
                    TaskCreationOptions.RunContinuationsAsynchronously);

                task = source.Task;
                _Cache.Add(zipCode, task);
            }
        }

        if (source is not null)
        {
            _ = CompleteLookupAsync(zipCode, source);
        }

        return await task.WaitAsync(cancellationToken);
    }

    private async Task CompleteLookupAsync(
        string zipCode,
        TaskCompletionSource<Location> source)
    {
        try
        {
            Location location = await _Lookup.LookupAsync(
                zipCode, CancellationToken.None);

            source.SetResult(location);
        }
        catch (OperationCanceledException exception)
        {
            RemoveEntry(zipCode);
            source.SetCanceled(exception.CancellationToken);
        }
        catch (Exception exception)
        {
            RemoveEntry(zipCode);
            source.SetException(exception);
        }
    }

    private void RemoveEntry(string zipCode)
    {
        lock (_Lock)
        {
            _Cache.Remove(zipCode);
        }
    }
}