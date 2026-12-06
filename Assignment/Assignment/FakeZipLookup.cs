namespace Assignment;

public class FakeZipLookup : IZipLookup
{
    private int _callCount = 0;
    private readonly TaskCompletionSource<Location> _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int CallCount => _callCount;

    public required int MaxThreads { get; init; }

    public async Task<Location> LookupAsync(string zipCode, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Increment(ref _callCount) == MaxThreads)
            _completed.SetResult(new Location("Cheney", "WA"));

        return await _completed.Task;
    }
}