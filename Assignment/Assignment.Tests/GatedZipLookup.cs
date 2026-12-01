namespace Assignment.Tests;

public sealed class GatedZipLookup : IZipLookup
{
    private int _CallCount;

    public TaskCompletionSource<Location> Gate { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int CallCount => Volatile.Read(ref _CallCount);

    public Task<Location> LookupAsync(string zipCode, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _CallCount);
        return Gate.Task;
    }
}