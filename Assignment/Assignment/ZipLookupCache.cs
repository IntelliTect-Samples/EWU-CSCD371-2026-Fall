using System;
using System.Collections.Generic;
using System.Text;

namespace Assignment;

public sealed class ZipLookupCache : IZipCache
{
    private readonly IZipLookup _lookup;

    private readonly LookupRunner _runner;

    private readonly Lock _lock = new();

    private readonly Dictionary<string,
        TaskCompletionSource<Location>> _cache = [];

    private long _hits;
    private long _misses;

    public ZipLookupCache(IZipLookup lookup)
    {
        _lookup = lookup ??
            throw new ArgumentNullException(nameof(lookup));
        _runner = new LookupRunner();
    }

    public ZipLookupCache(IZipLookup lookup, int maxConcurrentLookups)
    {
        _lookup = lookup ??
            throw new ArgumentNullException(nameof(lookup));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxConcurrentLookups);
        _runner = new LookupRunner(maxConcurrentLookups);
    }

    public long Hits => Interlocked.Read(ref _hits);

    public long Misses => Interlocked.Read(ref _misses);

    public Task<Location> GetAsync(
        string zipCode,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipCode);

        ObjectDisposedException.ThrowIf(_runner.IsDisposed, this);

        cancellationToken.ThrowIfCancellationRequested();

        TaskCompletionSource<Location> tcs;
        bool startLookup = false;

        lock (_lock)
        {
            if (_cache.TryGetValue(zipCode, out tcs!))
            {
                Interlocked.Increment(ref _hits);
            }
            else
            {
                Interlocked.Increment(ref _misses);

                tcs = new TaskCompletionSource<Location>(
                    TaskCreationOptions.RunContinuationsAsynchronously);

                _cache[zipCode] = tcs;

                startLookup = true;
            }
        }

        if (startLookup)
        {
            _ = CompleteLookupAsync(zipCode, tcs);
        }

        return tcs.Task.WaitAsync(cancellationToken);
    }

    private async Task CompleteLookupAsync(
        string zipCode,
        TaskCompletionSource<Location> tcs)
    {
        try
        {
            Location location =
                await _runner.RunAsync(_lookup, zipCode);

            tcs.TrySetResult(location);
        }
        catch (OperationCanceledException ex)
        {
            lock (_lock)
            {
                _cache.Remove(zipCode);
            }

            tcs.TrySetCanceled(ex.CancellationToken);
        }
        catch (Exception ex)
        {
            lock (_lock)
            {
                _cache.Remove(zipCode);
            }

            tcs.TrySetException(ex);
        }
    }

    public void Dispose() => _runner.Dispose();
}
