namespace Assignment;

public class FakeZipLookup : IZipLookup
{
    private int _callCount = 0;
    private readonly TaskCompletionSource<Location> _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int CallCount => _callCount;

    public async Task<Location> LookupAsync(string zipCode, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _callCount);
        return await _completed.Task;
    }

    public async Task Complete()
    {
        _completed.SetResult(new Location("Cheney", "WA"));
    }
}