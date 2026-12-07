namespace Assignment.Tests;

internal sealed class GatedZipLookup : IZipLookup
{
    private readonly TaskCompletionSource<Location> _Gate =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private int _CallCount;

    public int CallCount => Volatile.Read(ref _CallCount);

    public Task<Location> LookupAsync(
        string zipCode,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _CallCount);
        return _Gate.Task;
    }

    public void Complete(Location location)
    {
        _Gate.SetResult(location);
    }
}