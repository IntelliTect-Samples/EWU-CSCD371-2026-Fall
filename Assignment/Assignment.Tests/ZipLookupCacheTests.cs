namespace Assignment.Tests;

[TestClass]
public sealed class ZipLookupCacheTests
{
    [TestMethod]
    public async Task OverlappingRequestsForSameZipUseOneLookup()
    {
        TaskCompletionSource<Location> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        LookupStub lookup = new((_, _) =>
        {
            Interlocked.Increment(ref calls);
            return gate.Task;
        });
        ZipLookupCache cache = new(lookup);
        Location expected = new("Spokane", "WA");

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("99201");
        int callsBeforeRelease = Volatile.Read(ref calls);
        gate.SetResult(expected);

        Assert.AreSame(expected, await first);
        Assert.AreSame(expected, await second);
        Assert.AreEqual(1, callsBeforeRelease);
        Assert.AreEqual(1, cache.Misses);
        Assert.AreEqual(1, cache.Hits);
        Assert.AreSame(expected, await cache.GetAsync("99201"));
        Assert.AreEqual(2, cache.Hits);
        Assert.AreEqual(1, calls);
    }

    [TestMethod]
    public async Task DifferentZipsCompleteIndependently()
    {
        TaskCompletionSource<Location> spokane = NewGate();
        TaskCompletionSource<Location> seattle = NewGate();
        ZipLookupCache cache = new(new LookupStub((zip, _) =>
            zip == "99201" ? spokane.Task : seattle.Task));

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("98101");

        Location expectedSeattle = new("Seattle", "WA");
        seattle.SetResult(expectedSeattle);
        Assert.AreSame(expectedSeattle, await second);
        Assert.IsFalse(first.IsCompleted);

        Location expectedSpokane = new("Spokane", "WA");
        spokane.SetResult(expectedSpokane);
        Assert.AreSame(expectedSpokane, await first);
        Assert.AreEqual(2, cache.Misses);
        Assert.AreEqual(0, cache.Hits);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task SharedFailurePreservesExceptionAndAllowsRetry(bool throwsSynchronously)
    {
        TaskCompletionSource<Location> gate = NewGate();
        InvalidOperationException failure = new("Lookup failed.");
        Location expected = new("Spokane", "WA");
        ZipLookupCache cache = null!;
        Task<Location>? second = null;
        int attempts = 0;
        LookupStub lookup = new((zip, _) =>
        {
            if (Interlocked.Increment(ref attempts) > 1)
            {
                return Task.FromResult(expected);
            }

            if (throwsSynchronously)
            {
                second = cache.GetAsync(zip, CancellationToken.None);
                throw failure;
            }

            return gate.Task;
        });
        cache = new(lookup);

        Task<Location> first = cache.GetAsync("99201");
        if (!throwsSynchronously)
        {
            second = cache.GetAsync("99201");
            gate.SetException(failure);
        }

        Assert.IsNotNull(second);
        Assert.AreSame(failure, await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => first));
        Assert.AreSame(failure, await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => second));
        Assert.AreEqual(1, attempts);

        Assert.AreSame(expected, await cache.GetAsync("99201"));
        Assert.AreEqual(2, attempts);
        Assert.AreEqual(2, cache.Misses);
        Assert.AreEqual(1, cache.Hits);
    }

    [TestMethod]
    public async Task FaultedLookupWithCancellationExceptionPreservesException()
    {
        TaskCompletionSource<Location> gate = NewGate();
        OperationCanceledException failure = new("Faulted lookup.");
        ZipLookupCache cache = new(new LookupStub((_, _) => gate.Task));

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("99201");
        gate.SetException(failure);

        Assert.AreSame(failure, await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => first));
        Assert.AreSame(failure, await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => second));
    }

    [TestMethod]
    public async Task CancellationOfFirstCallerDoesNotCancelSharedLookup()
    {
        using CancellationTokenSource source = new();
        TaskCompletionSource<Location> gate = NewGate();
        CancellationToken lookupToken = default;
        int calls = 0;
        ZipLookupCache cache = new(new LookupStub((_, token) =>
        {
            lookupToken = token;
            Interlocked.Increment(ref calls);
            return gate.Task;
        }));

        Task<Location> first = cache.GetAsync("99201", source.Token);
        Task<Location> second = cache.GetAsync("99201");
        source.Cancel();

        OperationCanceledException cancellation = await Assert.ThrowsAsync<OperationCanceledException>(() => first);
        Assert.AreEqual(source.Token, cancellation.CancellationToken);
        Assert.AreEqual(CancellationToken.None, lookupToken);
        Assert.IsFalse(second.IsCompleted);

        Location expected = new("Spokane", "WA");
        gate.SetResult(expected);
        Assert.AreSame(expected, await second);
        Assert.AreSame(expected, await cache.GetAsync("99201"));
        Assert.AreEqual(1, calls);
    }

    [TestMethod]
    public async Task CanceledLookupIsRemovedAndCanBeRetried()
    {
        TaskCompletionSource<Location> gate = NewGate();
        Location expected = new("Spokane", "WA");
        int calls = 0;
        ZipLookupCache cache = new(new LookupStub((_, _) =>
            Interlocked.Increment(ref calls) == 1 ? gate.Task : Task.FromResult(expected)));

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("99201");
        gate.SetCanceled(new CancellationToken(canceled: true));

        await Assert.ThrowsAsync<OperationCanceledException>(() => first);
        await Assert.ThrowsAsync<OperationCanceledException>(() => second);
        Assert.AreSame(expected, await cache.GetAsync("99201"));
        Assert.AreEqual(2, calls);
        Assert.AreEqual(2, cache.Misses);
        Assert.AreEqual(1, cache.Hits);
    }

    [TestMethod]
    public async Task AlreadyCanceledRequestStartsNoLookup()
    {
        ZipLookupCache cache = new(new LookupStub((_, _) => throw new AssertFailedException("Unexpected lookup.")));
        CancellationToken token = new(canceled: true);

        OperationCanceledException cancellation = await Assert.ThrowsAsync<OperationCanceledException>(
            () => cache.GetAsync("99201", token));

        Assert.AreEqual(token, cancellation.CancellationToken);
        Assert.AreEqual(0, cache.Misses);
        Assert.AreEqual(0, cache.Hits);
    }

    [TestMethod]
    public void NullLookupHasCorrectParameterName()
    {
        ArgumentNullException exception =
            Assert.ThrowsExactly<ArgumentNullException>(() => new ZipLookupCache(null!));
        Assert.AreEqual("lookup", exception.ParamName);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow(" \t")]
    public async Task InvalidZipHasCorrectParameterName(string? zip)
    {
        ZipLookupCache cache = new(new LookupStub((_, _) => throw new AssertFailedException("Unexpected lookup.")));
        ArgumentException exception;
        if (zip is null)
        {
            exception = await Assert.ThrowsExactlyAsync<ArgumentNullException>(
                async () => await cache.GetAsync(zip!));
        }
        else
        {
            exception = await Assert.ThrowsExactlyAsync<ArgumentException>(
                async () => await cache.GetAsync(zip));
        }

        Assert.AreEqual("zipCode", exception.ParamName);
    }

    [TestMethod]
    public async Task ConcurrentStressRequestsCoalesceAndCountsAddUp()
    {
        const int requestCount = 1200;
        string[] zips = ["99201", "98101", "97201", "83702"];
        int[] lookupCounts = new int[zips.Length];
        Location[] locations = [new("Spokane", "WA"), new("Seattle", "WA"),
            new("Portland", "OR"), new("Boise", "ID")];
        TaskCompletionSource start = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource allJoined = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int joined = 0;
        ZipLookupCache cache = new(new LookupStub(async (zip, _) =>
        {
            int index = Array.IndexOf(zips, zip);
            Interlocked.Increment(ref lookupCounts[index]);
            await release.Task;
            return locations[index];
        }));
        Task<Location>[] requests = new Task<Location>[requestCount];

        for (int i = 0; i < requests.Length; i++)
        {
            string zip = zips[i % zips.Length];
            requests[i] = Task.Run(async () =>
            {
                await start.Task;
                Task<Location> pending = cache.GetAsync(zip);
                if (Interlocked.Increment(ref joined) == requestCount)
                {
                    allJoined.SetResult();
                }
                return await pending;
            });
        }

        start.SetResult();
        await allJoined.Task;
        release.SetResult();
        Location[] results = await Task.WhenAll(requests);

        Assert.IsTrue(lookupCounts.All(count => count == 1));
        for (int i = 0; i < results.Length; i++)
        {
            Assert.AreSame(locations[i % locations.Length], results[i]);
        }
        Assert.AreEqual(zips.Length, cache.Misses);
        Assert.AreEqual(requestCount - zips.Length, cache.Hits);
    }

    private static TaskCompletionSource<Location> NewGate() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class LookupStub(Func<string, CancellationToken, Task<Location>> lookup) : IZipLookup
    {
        public Task<Location> LookupAsync(string zipCode, CancellationToken cancellationToken = default) =>
            lookup(zipCode, cancellationToken);
    }
}
