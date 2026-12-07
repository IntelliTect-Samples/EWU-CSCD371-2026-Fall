namespace Assignment;

public sealed class ZipLookupCache : IAsyncDisposable
{
    private readonly IZipLookup _Lookup;
    private readonly Lock _Lock = new();
    private readonly Dictionary<string, Task<Location>> _Cache = [];
    private readonly SemaphoreSlim _Semaphore;

    private int _Hits;
    private int _Misses;
    private Task? _DisposeTask;

    public ZipLookupCache(
        IZipLookup lookup,
        int maxConcurrentLookups = 10)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(
            maxConcurrentLookups);

        _Lookup = lookup;
        _Semaphore = new SemaphoreSlim(
            maxConcurrentLookups, maxConcurrentLookups);
    }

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
            ObjectDisposedException.ThrowIf(
                _DisposeTask is not null, this);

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
            await _Semaphore.WaitAsync();

            Location location;

            try
            {
                location = await _Lookup.LookupAsync(
                    zipCode, CancellationToken.None);
            }
            finally
            {
                _Semaphore.Release();
            }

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

    public ValueTask DisposeAsync()
    {
        lock (_Lock)
        {
            _DisposeTask ??= DisposeCoreAsync(
                _Cache.Values.ToArray());

            return new ValueTask(_DisposeTask);
        }
    }

    private async Task DisposeCoreAsync(Task<Location>[] tasks)
    {
        try
        {
            await Task.WhenAll(tasks);
        }
        catch (Exception)
        {
            // Lookup failures are reported to their callers.
        }
        finally
        {
            _Semaphore.Dispose();
        }
    }
}