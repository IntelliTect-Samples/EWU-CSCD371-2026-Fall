namespace Assignment.Tests.Fakes;

/// <summary>
/// A fake <see cref="IZipLookup"/> whose lookups do not finish until the test
/// releases them, so tests control exactly when (and how) each lookup completes.
/// Calls for a ZIP code share its gate until the gate is released; the next call
/// after that gets a new gate.
/// </summary>
public sealed class GatedZipLookup : IZipLookup
{
    private readonly Lock _Lock = new();
    private readonly Dictionary<string, TaskCompletionSource<Location>> _Gates = [];
    private readonly Dictionary<string, int> _CallCounts = [];
    private int _TotalCalls;

    public int TotalCalls
    {
        get { lock (_Lock) { return _TotalCalls; } }
    }

    public int CallCount(string zipCode)
    {
        lock (_Lock)
        {
            return _CallCounts.GetValueOrDefault(zipCode);
        }
    }

    public Task<Location> LookupAsync(string zipCode, CancellationToken cancellationToken = default)
    {
        lock (_Lock)
        {
            _TotalCalls++;
            _CallCounts[zipCode] = _CallCounts.GetValueOrDefault(zipCode) + 1;
            if (!_Gates.TryGetValue(zipCode, out TaskCompletionSource<Location>? gate) || gate.Task.IsCompleted)
            {
                gate = new TaskCompletionSource<Location>(TaskCreationOptions.RunContinuationsAsynchronously);
                _Gates[zipCode] = gate;
            }
            return gate.Task;
        }
    }

    public void Complete(string zipCode, Location location) => PendingGate(zipCode).SetResult(location);

    public void Fail(string zipCode, Exception exception) => PendingGate(zipCode).SetException(exception);

    public void Cancel(string zipCode) => PendingGate(zipCode).SetCanceled();

    private TaskCompletionSource<Location> PendingGate(string zipCode)
    {
        lock (_Lock)
        {
            return _Gates.TryGetValue(zipCode, out TaskCompletionSource<Location>? gate) && !gate.Task.IsCompleted
                ? gate
                : throw new InvalidOperationException($"No lookup for '{zipCode}' is waiting to be released.");
        }
    }
}
