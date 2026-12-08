using System.Collections.Concurrent;

namespace Assignment;

/// <summary>
/// Thread-safe ZIP cache built on <see cref="ConcurrentDictionary{TKey, TValue}"/> of
/// <see cref="Lazy{T}"/>. <c>GetOrAdd</c> may build several candidate <see cref="Lazy{T}"/>
/// wrappers under contention, but building one is cheap and starts nothing; only the single
/// stored wrapper's <see cref="Lazy{T}.Value"/> is ever evaluated, so exactly one lookup runs.
/// </summary>
public sealed class LazyZipLookupCache : IZipCache
{
    private readonly IZipLookup _Lookup;
    private readonly LookupRunner _Runner;
    private readonly ConcurrentDictionary<string, Lazy<Task<Location>>> _Entries = new(StringComparer.Ordinal);

    private long _Hits;
    private long _Misses;

    /// <summary>Creates a cache with no limit on concurrent lookups.</summary>
    public LazyZipLookupCache(IZipLookup lookup)
    {
        _Lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
        _Runner = new LookupRunner();
    }

    /// <summary>Creates a cache that allows at most <paramref name="maxConcurrentLookups"/> lookups in flight.</summary>
    public LazyZipLookupCache(IZipLookup lookup, int maxConcurrentLookups)
    {
        _Lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxConcurrentLookups);
        _Runner = new LookupRunner(maxConcurrentLookups);
    }

    /// <inheritdoc />
    public long Hits => Interlocked.Read(ref _Hits);

    /// <inheritdoc />
    public long Misses => Interlocked.Read(ref _Misses);

    /// <inheritdoc />
    public Task<Location> GetAsync(string zipCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipCode);
        ObjectDisposedException.ThrowIf(_Runner.IsDisposed, this);

        // An already-canceled caller must not start (or even join) a lookup.
        cancellationToken.ThrowIfCancellationRequested();

        // WaitAsync gives this caller its own task: canceling it ends only this wait.
        return GetOrStartLookup(zipCode).WaitAsync(cancellationToken);
    }

    /// <inheritdoc />
    public void Dispose() => _Runner.Dispose();

    private Task<Location> GetOrStartLookup(string zipCode)
    {
        // Fast path: a hit allocates nothing.
        if (_Entries.TryGetValue(zipCode, out Lazy<Task<Location>>? existing))
        {
            Interlocked.Increment(ref _Hits);
            return existing.Value;
        }

        Lazy<Task<Location>>? candidate = null;
        candidate = new Lazy<Task<Location>>(
            () => LookupAndEvictOnFailureAsync(zipCode, candidate!),
            LazyThreadSafetyMode.ExecutionAndPublication);

        Lazy<Task<Location>> entry = _Entries.GetOrAdd(zipCode, candidate);

        if (ReferenceEquals(entry, candidate))
        {
            Interlocked.Increment(ref _Misses);
        }
        else
        {
            Interlocked.Increment(ref _Hits);
        }

        return entry.Value;
    }

    private async Task<Location> LookupAndEvictOnFailureAsync(string zipCode, Lazy<Task<Location>> entry)
    {
        try
        {
            return await _Runner.RunAsync(_Lookup, zipCode).ConfigureAwait(false);
        }
        catch
        {
            // Failed and canceled lookups are not cached. Remove only this entry, never a newer
            // one, then rethrow so the shared task carries the original exception instance.
            _Entries.TryRemove(KeyValuePair.Create(zipCode, entry));
            throw;
        }
    }
}
