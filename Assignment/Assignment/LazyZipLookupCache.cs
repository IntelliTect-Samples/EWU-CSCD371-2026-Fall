using System.Collections.Concurrent;

namespace Assignment;

/// <summary>
/// Same behavior as <see cref="ZipLookupCache"/>, built on ConcurrentDictionary and Lazy.
/// GetOrAdd may create extra Lazy objects, but only the stored one is ever started.
/// </summary>
public sealed class LazyZipLookupCache(IZipLookup lookup) : IZipCache
{
    private readonly IZipLookup _Lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
    private readonly ConcurrentDictionary<string, Lazy<Task<Location>>> _Entries = new();
    private int _Hits;
    private int _Misses;

    public int Hits => Volatile.Read(ref _Hits);
    public int Misses => Volatile.Read(ref _Misses);

    public Task<Location> GetAsync(string zipCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipCode);

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<Location>(cancellationToken);
        }

        Lazy<Task<Location>>? candidate = null;
        candidate = new(() => LookupAndEvictOnFailureAsync(zipCode, candidate!));
        Lazy<Task<Location>> entry = _Entries.GetOrAdd(zipCode, candidate);

        if (ReferenceEquals(entry, candidate))
        {
            Interlocked.Increment(ref _Misses);
        }
        else
        {
            Interlocked.Increment(ref _Hits);
        }

        return entry.Value.WaitAsync(cancellationToken);
    }

    private async Task<Location> LookupAndEvictOnFailureAsync(string zipCode, Lazy<Task<Location>> self)
    {
        try
        {
            return await _Lookup.LookupAsync(zipCode);
        }
        catch
        {
            // Remove only our own entry, never a newer one for the same ZIP.
            _Entries.TryRemove(KeyValuePair.Create(zipCode, self));
            throw;
        }
    }
}
