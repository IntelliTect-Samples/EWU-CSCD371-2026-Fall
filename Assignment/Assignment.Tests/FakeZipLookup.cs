using System.Collections.Concurrent;

namespace Assignment.Tests;

/// <summary>
/// Fake <see cref="IZipLookup"/> whose lookups finish only when the test opens their "gate".
/// Each ZIP code has its own gate (a <see cref="TaskCompletionSource{TResult}"/>), so a test
/// decides exactly when, and how, each lookup completes. No sleeps or timing are involved.
/// </summary>
internal sealed class FakeZipLookup : IZipLookup
{
    private readonly Lock _Lock = new();
    private readonly Dictionary<string, TaskCompletionSource<Location>> _Gates = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _CallsByZip = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<CancellationToken> _Tokens = new();
    private readonly List<(int Count, TaskCompletionSource Signal)> _CallWaiters = [];

    private int _Calls;
    private int _InFlight;
    private int _MaxInFlight;

    /// <summary>Total number of calls to <see cref="LookupAsync"/>.</summary>
    public int Calls => Volatile.Read(ref _Calls);

    /// <summary>Lookups that have been called but whose gate has not been opened yet.</summary>
    public int InFlight => Volatile.Read(ref _InFlight);

    /// <summary>The largest value <see cref="InFlight"/> ever reached.</summary>
    public int MaxInFlight => Volatile.Read(ref _MaxInFlight);

    /// <summary>The cancellation tokens the cache passed to the lookup.</summary>
    public IReadOnlyCollection<CancellationToken> TokensReceived => _Tokens;

    /// <summary>When set, the next calls throw this exception before returning a task.</summary>
    public Exception? ThrowSynchronously { get; set; }

    /// <summary>Runs inside <see cref="LookupAsync"/>, before the gate task is returned.</summary>
    public Action<string>? OnLookup { get; set; }

    public int CallsFor(string zipCode) => _CallsByZip.GetValueOrDefault(zipCode);

    public Task<Location> LookupAsync(string zipCode, CancellationToken cancellationToken = default)
    {
        _CallsByZip.AddOrUpdate(zipCode, 1, (_, count) => count + 1);
        _Tokens.Enqueue(cancellationToken);
        int calls = Interlocked.Increment(ref _Calls);
        SignalCallWaiters(calls);

        OnLookup?.Invoke(zipCode);

        if (ThrowSynchronously is { } exception)
        {
            throw exception;
        }

        int inFlight = Interlocked.Increment(ref _InFlight);
        UpdateMax(inFlight);
        return GetGate(zipCode).Task;
    }

    /// <summary>Opens the gate for <paramref name="zipCode"/> with a result.</summary>
    public void Complete(string zipCode, Location location) => Open(zipCode).SetResult(location);

    /// <summary>Opens the gate for <paramref name="zipCode"/> with a fault.</summary>
    public void Fail(string zipCode, Exception exception) => Open(zipCode).SetException(exception);

    /// <summary>Opens the gate for <paramref name="zipCode"/> as canceled.</summary>
    public void Cancel(string zipCode) => Open(zipCode).SetCanceled();

    /// <summary>
    /// Completes once at least <paramref name="count"/> calls have been made. Used when a lookup
    /// starts on another thread (for example after a semaphore is released).
    /// </summary>
    public Task WaitForCallsAsync(int count)
    {
        lock (_Lock)
        {
            if (Calls >= count)
            {
                return Task.CompletedTask;
            }

            TaskCompletionSource signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _CallWaiters.Add((count, signal));
            return signal.Task;
        }
    }

    // Removes the gate, so the next lookup of the same ZIP code gets a fresh one.
    private TaskCompletionSource<Location> Open(string zipCode)
    {
        TaskCompletionSource<Location> gate;
        lock (_Lock)
        {
            gate = GetGateLocked(zipCode);
            _Gates.Remove(zipCode);
        }

        Interlocked.Decrement(ref _InFlight);
        return gate;
    }

    private TaskCompletionSource<Location> GetGate(string zipCode)
    {
        lock (_Lock)
        {
            return GetGateLocked(zipCode);
        }
    }

    private TaskCompletionSource<Location> GetGateLocked(string zipCode)
    {
        if (!_Gates.TryGetValue(zipCode, out TaskCompletionSource<Location>? gate))
        {
            gate = new TaskCompletionSource<Location>(TaskCreationOptions.RunContinuationsAsynchronously);
            _Gates.Add(zipCode, gate);
        }

        return gate;
    }

    private void SignalCallWaiters(int calls)
    {
        lock (_Lock)
        {
            for (int i = _CallWaiters.Count - 1; i >= 0; i--)
            {
                if (calls >= _CallWaiters[i].Count)
                {
                    _CallWaiters[i].Signal.SetResult();
                    _CallWaiters.RemoveAt(i);
                }
            }
        }
    }

    private void UpdateMax(int value)
    {
        int current = Volatile.Read(ref _MaxInFlight);
        while (value > current)
        {
            int previous = Interlocked.CompareExchange(ref _MaxInFlight, value, current);
            if (previous == current)
            {
                return;
            }

            current = previous;
        }
    }
}
