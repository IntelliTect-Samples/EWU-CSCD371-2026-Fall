namespace Assignment;

/// <summary>
/// A thread-safe cache over a slow, unreliable <see cref="IZipLookup"/>.
/// Concurrent requests for the same ZIP code share a single lookup; failed
/// or canceled lookups are not cached; each caller's cancellation token
/// cancels only that caller's wait.
/// </summary>
public sealed class ZipLookupCache(IZipLookup lookup)
{
    private readonly IZipLookup _Lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
    private readonly Lock _Lock = new();
    private readonly Dictionary<string, Task<Location>> _Entries = [];
    private int _Hits;
    private int _Misses;

    /// <summary>Requests served by an existing entry, completed or still in flight.</summary>
    public int Hits => Volatile.Read(ref _Hits);

    /// <summary>Requests that started a lookup.</summary>
    public int Misses => Volatile.Read(ref _Misses);

    public Task<Location> GetAsync(string zipCode, CancellationToken cancellationToken = default)
    {
        // Not async, so invalid arguments throw immediately rather than from the returned task.
        ArgumentException.ThrowIfNullOrWhiteSpace(zipCode);

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<Location>(cancellationToken);
        }

        TaskCompletionSource<Location>? source = null;
        Task<Location>? entry;
        lock (_Lock)
        {
            if (_Entries.TryGetValue(zipCode, out entry))
            {
                Interlocked.Increment(ref _Hits);
            }
            else
            {
                // Publish the task before the lookup starts so concurrent callers find it.
                source = new TaskCompletionSource<Location>(TaskCreationOptions.RunContinuationsAsynchronously);
                entry = source.Task;
                _Entries.Add(zipCode, entry);
                Interlocked.Increment(ref _Misses);
            }
        }

        if (source is not null)
        {
            // Started outside the lock. RunLookupAsync never throws; it reports through source.
            _ = RunLookupAsync(zipCode, source);
        }

        // Cancels only this caller's wait; the shared lookup keeps running.
        return entry.WaitAsync(cancellationToken);
    }

    private async Task RunLookupAsync(string zipCode, TaskCompletionSource<Location> source)
    {
        try
        {
            // No caller's token: one caller canceling must not cancel the lookup for everyone.
            Location location = await _Lookup.LookupAsync(zipCode, CancellationToken.None).ConfigureAwait(false);
            source.SetResult(location);
        }
        catch (OperationCanceledException exception)
        {
            Remove(zipCode, source.Task);
            source.SetCanceled(exception.CancellationToken);
        }
        catch (Exception exception)
        {
            // Catches synchronous throws from LookupAsync as well as faulted tasks.
            Remove(zipCode, source.Task);
            source.SetException(exception);
        }
    }

    // Remove before completing the source, so a caller that retries after observing
    // the failure starts a new lookup instead of getting the failed entry back.
    private void Remove(string zipCode, Task<Location> entry)
    {
        lock (_Lock)
        {
            if (_Entries.TryGetValue(zipCode, out Task<Location>? current) && current == entry)
            {
                _Entries.Remove(zipCode);
            }
        }
    }
}
