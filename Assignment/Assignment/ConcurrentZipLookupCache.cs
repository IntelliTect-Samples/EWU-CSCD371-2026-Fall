using System.Collections.Concurrent;

namespace Assignment;

public class ConcurrentZipLookupCache(IZipLookup lookup) : IZipLookupCache
{
    private readonly IZipLookup _Lookup =
        lookup ?? throw new ArgumentNullException(nameof(lookup));

    private readonly ConcurrentDictionary<string, Lazy<Task<Location>>>
        _Cache = new();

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

        TaskCompletionSource<Location>? source = null;

        Lazy<Task<Location>> candidate = new(
            () =>
            {
                source = new(
                    TaskCreationOptions.RunContinuationsAsynchronously);

                return source.Task;
            },
            LazyThreadSafetyMode.ExecutionAndPublication);

        Lazy<Task<Location>> entry =
            _Cache.GetOrAdd(zipCode, candidate);

        Task<Location> task = entry.Value;

        if (ReferenceEquals(candidate, entry))
        {
            Interlocked.Increment(ref _Misses);

            _ = CompleteLookupAsync(zipCode, source!);
        }
        else
        {
            Interlocked.Increment(ref _Hits);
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
            _Cache.TryRemove(zipCode, out _);

            source.SetCanceled(exception.CancellationToken);
        }
        catch (Exception exception)
        {
            _Cache.TryRemove(zipCode, out _);

            source.SetException(exception);
        }
    }
}