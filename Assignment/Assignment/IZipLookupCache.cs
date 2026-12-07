namespace Assignment;

public interface IZipLookupCache
{
    int Hits { get; }

    int Misses { get; }

    Task<Location> GetAsync(
        string zipCode,
        CancellationToken cancellationToken = default);
}