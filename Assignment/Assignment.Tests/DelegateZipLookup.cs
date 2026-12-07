namespace Assignment.Tests;

internal sealed class DelegateZipLookup(
    Func<string, CancellationToken, Task<Location>> lookup) : IZipLookup
{
    public Task<Location> LookupAsync(
        string zipCode,
        CancellationToken cancellationToken = default)
    {
        return lookup(zipCode, cancellationToken);
    }
}