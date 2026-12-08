using System.Collections.Concurrent;

namespace Assignment;

// Intentionally NOT thread-safe. See README.md.
public class ZipCache(IZipLookup lookup)
{
    private readonly IZipLookup _Lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));

    private readonly ConcurrentDictionary<string, Location> _Cache = [];
    private readonly ConcurrentDictionary<string, TaskCompletionSource<Location>> _InFlight = [];

    private int _hits = 0;
    private int _misses = 0;

    public int Hits => _hits;
    public int Misses => _misses;

    private readonly Lock _stateLock = new();

    public async Task<Location> GetAsync(string zipCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipCode);

        TaskCompletionSource<Location>? tcs;
        bool isOwner;
        Location? location;

        using (_stateLock.EnterScope())
        {
            if (_Cache.TryGetValue(zipCode, out location))
            {
                Interlocked.Increment(ref _hits);
                return location;
            }

            if (_InFlight.TryGetValue(zipCode, out tcs))
            {
                isOwner = false;
            }
            else
            {
                tcs = new TaskCompletionSource<Location>();
                _InFlight[zipCode] = tcs;
                isOwner = true;
            }

        }

        if (isOwner)
        {

            Interlocked.Increment(ref _misses);

            try
            {
                location = await _Lookup.LookupAsync(zipCode, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _InFlight.TryRemove(zipCode, out _);
                tcs.SetException(ex);
                throw;
            }

            _InFlight.TryRemove(zipCode, out _);
            _Cache[zipCode] = location;


            tcs.SetResult(location);
        }

        else
        {
            Interlocked.Increment(ref _hits);
        }

        return await tcs.Task.WaitAsync(cancellationToken);
    }
}
