using System;
using System.Collections.Generic;
using System.Text;

namespace Assignment;

public sealed class GatedZipLookup : IZipLookup
{
    private readonly TaskCompletionSource<Location> _gate =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private int _calls;

    public int Calls => _calls;

    public Task<Location> LookupAsync(
        string zipCode,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);

        return _gate.Task;
    }

    public void Complete(Location location)
    {
        _gate.SetResult(location);
    }
}