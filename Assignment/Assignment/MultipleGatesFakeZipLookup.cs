using System.Collections.Concurrent;

namespace Assignment;

public class MultipleGatesFakeZipLookup : IZipLookup
{
    private int _callCount = 0;

    public int CallCount => _callCount;

    public ConcurrentDictionary<string, TaskCompletionSource<Location>> Gates { get; } = [];
    public ConcurrentDictionary<string, int> CallCounts { get; } = [];

    public async Task<Location> LookupAsync(string zipCode, CancellationToken cancellationToken = default)
    {
        TaskCompletionSource<Location> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Gates[zipCode] = gate;
        CallCounts.AddOrUpdate(zipCode, 1, (_, c) => c + 1);
        Interlocked.Increment(ref _callCount);
        return await gate.Task;
    }


    public bool TryComplete(string zipCode, Location location)
    {
        if (Gates.TryRemove(zipCode, out var tcs))
        {
            return tcs.TrySetResult(location);
        }

        return false;
    }

    public bool IsInFlight(string zipCode)
    {
        return Gates.TryGetValue(zipCode, out var tcs) && !tcs.Task.IsCompleted;
    }

}
