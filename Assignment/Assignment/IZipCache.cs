namespace Assignment;

public interface IZipCache
{
    int Hits { get; }

    int Misses { get; }

    Task<Location> GetAsync(string zipCode, CancellationToken cancellationToken = default);
}
