using System.Collections.Concurrent;

namespace Assignment.Tests;

public sealed class GatedZipLookup : IZipLookup
{
    private readonly ConcurrentDictionary<string, int>
        _CallCounts = new();

    private readonly ConcurrentDictionary<string,
        TaskCompletionSource<Location>> _Gates = new();

    public int GetCallCount(string zipCode)
    {
        return _CallCounts.TryGetValue(zipCode, out int count)
            ? count : 0;
    }

    private TaskCompletionSource<Location> GetGate(string zipCode)
    {
        return _Gates.GetOrAdd(zipCode, _ =>
            new TaskCompletionSource<Location>(
                TaskCreationOptions.RunContinuationsAsynchronously));
    }

    public Task<Location> LookupAsync(
        string zipCode,
        CancellationToken cancellationToken = default)
    {
        _CallCounts.AddOrUpdate(zipCode, 1,
            (_, count) => count + 1);

        return GetGate(zipCode).Task.WaitAsync(cancellationToken);
    }

    public void Complete(string zipCode, Location location)
    {
        GetGate(zipCode).SetResult(location);
    }

    public void Fail(string zipCode, Exception exception)
    {
        GetGate(zipCode).SetException(exception);
    }
}