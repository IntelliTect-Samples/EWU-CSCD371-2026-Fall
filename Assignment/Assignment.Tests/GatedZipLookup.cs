using System.Collections.Concurrent;

namespace Assignment.Tests;

public sealed class GatedZipLookup : IZipLookup
{
    private readonly ConcurrentDictionary<string, TaskCompletionSource<Location>> _Gates = new();
    private readonly ConcurrentDictionary<string, int> _CallsPerZip = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _Started = new();
    private int _CallCount;

    public int CallCount => Volatile.Read(ref _CallCount);

    public int CallsFor(string zipCode) => _CallsPerZip.GetValueOrDefault(zipCode);

    /// <summary>Completes once a lookup for this ZIP code has been started.</summary>
    public Task StartedFor(string zipCode) => StartSignal(zipCode).Task;

    public TaskCompletionSource<Location> GateFor(string zipCode) =>
        _Gates.GetOrAdd(zipCode, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));

    public Task<Location> LookupAsync(string zipCode, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _CallCount);
        _CallsPerZip.AddOrUpdate(zipCode, 1, (_, count) => count + 1);
        StartSignal(zipCode).TrySetResult();
        return GateFor(zipCode).Task;
    }

    private TaskCompletionSource StartSignal(string zipCode) =>
        _Started.GetOrAdd(zipCode, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
}
