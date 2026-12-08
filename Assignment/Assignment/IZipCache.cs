namespace Assignment;

/// <summary>
/// A cache in front of an <see cref="IZipLookup"/> that many callers can use at the same time.
/// Disposing it stops new requests; lookups already in flight still complete.
/// </summary>
public interface IZipCache : IDisposable
{
    /// <summary>Number of requests served by an existing entry, whether completed or still in flight.</summary>
    long Hits { get; }

    /// <summary>Number of requests that started a lookup.</summary>
    long Misses { get; }

    /// <summary>
    /// Gets the location for <paramref name="zipCode"/>, starting at most one lookup per ZIP code at a time.
    /// </summary>
    /// <param name="zipCode">The ZIP code to look up.</param>
    /// <param name="cancellationToken">Cancels only this caller's wait, never the shared lookup.</param>
    Task<Location> GetAsync(string zipCode, CancellationToken cancellationToken = default);
}
