namespace Assignment.Tests.Fakes;

/// <summary>A fake <see cref="IZipLookup"/> whose behavior is supplied by the test.</summary>
public sealed class DelegateZipLookup(Func<string, Task<Location>> lookup) : IZipLookup
{
    private int _Calls;

    public int Calls => Volatile.Read(ref _Calls);

    public Task<Location> LookupAsync(string zipCode, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _Calls);
        return lookup(zipCode);
    }
}
