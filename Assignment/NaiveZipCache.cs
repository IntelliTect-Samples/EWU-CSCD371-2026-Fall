namespace Assignment;

// Intentionally NOT thread-safe. See README.md.
public class NaiveZipCache(IZipLookup lookup)
{
    private readonly IZipLookup _Lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
    private readonly Dictionary<string, Location> _Cache = [];

    public int Hits { get; private set; }
    public int Misses { get; private set; }

    public async Task<Location> GetAsync(string zipCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipCode);

        if (_Cache.TryGetValue(zipCode, out Location? location))
        {
            Hits++;
            return location;
        }

        Misses++;
        location = await _Lookup.LookupAsync(zipCode, cancellationToken);
        _Cache[zipCode] = location;
        return location;
    }
}
