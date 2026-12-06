namespace Assignment;

public class ZipLookupCache(IZipLookup lookup)
{
    private readonly IZipLookup _Lookup =
        lookup ?? throw new ArgumentNullException(nameof(lookup));

    private readonly Lock _Lock = new();
    private readonly Dictionary<string, Task<Location>> _Cache = [];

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

        TaskCompletionSource<Location>? completion = null;
        Task<Location> task;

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

                completion = new(
                    TaskCreationOptions.RunContinuationsAsynchronously);

                task = completion.Task;
                _Cache.Add(zipCode, task);
            }
        }

        if (completion is not null)
        {
            _ = CompleteLookupAsync(zipCode, completion);
        }

        return await task.WaitAsync(cancellationToken);
    }

    private async Task CompleteLookupAsync(
        string zipCode,
        TaskCompletionSource<Location> completion)
    {
        try
        {
            Location location = await _Lookup.LookupAsync(
                zipCode, CancellationToken.None);

            completion.SetResult(location);
        }
        catch (Exception exception)
        {
            lock (_Lock)
            {
                _Cache.Remove(zipCode);

                if (exception is OperationCanceledException canceled)
                {
                    completion.SetCanceled(canceled.CancellationToken);
                }
                else
                {
                    completion.SetException(exception);
                }
            }
        }
    }
}