namespace Assignment;

public sealed class ZipLookupCache(IZipLookup lookup)
{
    private readonly IZipLookup _Lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
    private readonly Lock _Lock = new();
    private readonly Dictionary<string, Task<Location>> _Entries = [];
    private int _Hits;
    private int _Misses;

    public int Hits => Volatile.Read(ref _Hits);
    public int Misses => Volatile.Read(ref _Misses);

    public Task<Location> GetAsync(string zipCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipCode);
        TaskCompletionSource<Location>? newEntry = null;
        Task<Location> sharedTask;

        lock (_Lock)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled<Location>(cancellationToken);
            }

            if (_Entries.TryGetValue(zipCode, out Task<Location>? existing))
            {
                sharedTask = existing;
                Interlocked.Increment(ref _Hits);
            }
            else
            {
                newEntry = new(TaskCreationOptions.RunContinuationsAsynchronously);
                sharedTask = newEntry.Task;
                _Entries.Add(zipCode, sharedTask);
                Interlocked.Increment(ref _Misses);
            }
        }

        if (newEntry is not null)
        {
            _ = CompleteLookupAsync(zipCode, newEntry);
        }

        return sharedTask.WaitAsync(cancellationToken);
    }

    private async Task CompleteLookupAsync(string zipCode, TaskCompletionSource<Location> entry)
    {
        Task<Location>? lookupTask = null;
        try
        {
            lookupTask = _Lookup.LookupAsync(zipCode, CancellationToken.None);
            Location location = await lookupTask.ConfigureAwait(false);
            entry.SetResult(location);
        }
        catch (OperationCanceledException exception) when (lookupTask?.IsFaulted != true)
        {
            RemoveEntry(zipCode);
            entry.SetCanceled(exception.CancellationToken);
        }
        catch (Exception exception)
        {
            RemoveEntry(zipCode);
            entry.SetException(exception);
        }
    }

    private void RemoveEntry(string zipCode)
    {
        lock (_Lock)
        {
            _Entries.Remove(zipCode);
        }
    }
}
