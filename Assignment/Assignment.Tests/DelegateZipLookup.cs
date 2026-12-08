namespace Assignment.Tests;

public sealed class DelegateZipLookup(
    Func<string, Task<Location>> onLookup) : IZipLookup
{
    private int _CallCount;

    public int CallCount => Volatile.Read(ref _CallCount);

    public Task<Location> LookupAsync(
        string zipCode,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _CallCount);

        return onLookup(zipCode);
    }
}