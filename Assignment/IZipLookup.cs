namespace Assignment;

public interface IZipLookup
{
    Task<Location> LookupAsync(string zipCode, CancellationToken cancellationToken = default);
}
