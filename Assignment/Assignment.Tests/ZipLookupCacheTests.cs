namespace Assignment.Tests;

[TestClass]
public class ZipLookupCacheTests
{
    private static IZipLookupCache CreateCache(
        IZipLookup lookup,
        bool useConcurrent)
    {
        return useConcurrent
            ? new ConcurrentZipLookupCache(lookup)
            : new ZipLookupCache(lookup);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ConcurrentRequestsForSameZipPerformOneLookup(bool useConcurrent)
    {
        GatedZipLookup lookup = new();
        IZipLookupCache cache = CreateCache(lookup, useConcurrent);

        Location expected = new("Spokane", "WA");

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("99201");

        lookup.Complete(expected);

        Location firstResult = await first;
        Location secondResult = await second;

        Assert.AreEqual(expected, firstResult);
        Assert.AreEqual(expected, secondResult);
        Assert.AreEqual(1, lookup.CallCount);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CompletedLookupIsCached(bool useConcurrent)
    {
        GatedZipLookup lookup = new();
        IZipLookupCache cache = CreateCache(lookup, useConcurrent);

        Location expected = new("Spokane", "WA");

        Task<Location> first = cache.GetAsync("99201");

        lookup.Complete(expected);

        Assert.AreSame(expected, await first);
        Assert.AreSame(expected, await cache.GetAsync("99201"));

        Assert.AreEqual(1, lookup.CallCount);
        Assert.AreEqual(1, cache.Misses);
        Assert.AreEqual(1, cache.Hits);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task InFlightRequestsCountAsHits(bool useConcurrent)
    {
        GatedZipLookup lookup = new();
        IZipLookupCache cache = CreateCache(lookup, useConcurrent);

        Location expected = new("Spokane", "WA");

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("99201");
        Task<Location> third = cache.GetAsync("99201");

        Assert.AreEqual(1, lookup.CallCount);
        Assert.AreEqual(1, cache.Misses);
        Assert.AreEqual(2, cache.Hits);

        lookup.Complete(expected);

        Assert.AreSame(expected, await first);
        Assert.AreSame(expected, await second);
        Assert.AreSame(expected, await third);

        Assert.AreSame(expected, await cache.GetAsync("99201"));

        Assert.AreEqual(1, cache.Misses);
        Assert.AreEqual(3, cache.Hits);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task DifferentZipCodesDoNotWaitForEachOther(bool useConcurrent)
    {
        GatedZipLookup spokaneLookup = new();
        GatedZipLookup seattleLookup = new();

        DelegateZipLookup lookup = new((zipCode, token) =>
            zipCode == "99201"
                ? spokaneLookup.LookupAsync(zipCode, token)
                : seattleLookup.LookupAsync(zipCode, token));

        IZipLookupCache cache = CreateCache(lookup, useConcurrent);

        Location spokane = new("Spokane", "WA");
        Location seattle = new("Seattle", "WA");

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("98101");

        Assert.AreEqual(1, spokaneLookup.CallCount);
        Assert.AreEqual(1, seattleLookup.CallCount);

        seattleLookup.Complete(seattle);

        Assert.AreSame(seattle, await second);
        Assert.IsFalse(first.IsCompleted);

        spokaneLookup.Complete(spokane);

        Assert.AreSame(spokane, await first);

        Assert.AreEqual(2, cache.Misses);
        Assert.AreEqual(0, cache.Hits);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task FailedLookupSharesExceptionAndAllowsRetry(bool useConcurrent)
    {
        TaskCompletionSource<Location> gate =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        Location expected = new("Spokane", "WA");

        InvalidOperationException failure =
            new("ZIP lookup failed.");

        int calls = 0;

        DelegateZipLookup lookup = new((_, _) =>
            Interlocked.Increment(ref calls) == 1
                ? gate.Task
                : Task.FromResult(expected));

        IZipLookupCache cache = CreateCache(lookup, useConcurrent);

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("99201");

        Assert.AreEqual(1, calls);

        gate.SetException(failure);

        InvalidOperationException firstException =
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                () => first);

        InvalidOperationException secondException =
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                () => second);

        Assert.AreSame(failure, firstException);
        Assert.AreSame(failure, secondException);

        Assert.AreSame(expected, await cache.GetAsync("99201"));

        Assert.AreEqual(2, calls);
        Assert.AreEqual(2, cache.Misses);
        Assert.AreEqual(1, cache.Hits);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AlreadyFaultedTaskIsNotCached(bool useConcurrent)
    {
        Location expected = new("Spokane", "WA");

        InvalidOperationException failure =
            new("ZIP lookup failed.");

        int calls = 0;

        DelegateZipLookup lookup = new((_, _) =>
            Interlocked.Increment(ref calls) == 1
                ? Task.FromException<Location>(failure)
                : Task.FromResult(expected));

        IZipLookupCache cache = CreateCache(lookup, useConcurrent);

        InvalidOperationException exception =
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                () => cache.GetAsync("99201"));

        Assert.AreSame(failure, exception);

        Assert.AreSame(expected, await cache.GetAsync("99201"));
        Assert.AreEqual(2, calls);
        Assert.AreEqual(2, cache.Misses);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task SynchronousExceptionDoesNotLeaveWaitersHanging(bool useConcurrent)
    {
        TaskCompletionSource started =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        using ManualResetEventSlim release = new(false);

        Location expected = new("Spokane", "WA");

        InvalidOperationException failure =
            new("Lookup threw synchronously.");

        int calls = 0;

        DelegateZipLookup lookup = new((_, _) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                started.SetResult();
                release.Wait();

                throw failure;
            }

            return Task.FromResult(expected);
        });

        IZipLookupCache cache = CreateCache(lookup, useConcurrent);

        Task<Location> first =
            Task.Run(() => cache.GetAsync("99201"));

        await started.Task;

        Task<Location> second;

        try
        {
            second = cache.GetAsync("99201");
        }
        finally
        {
            release.Set();
        }

        InvalidOperationException firstException =
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                () => first);

        InvalidOperationException secondException =
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                () => second);

        Assert.AreSame(failure, firstException);
        Assert.AreSame(failure, secondException);
        Assert.AreEqual(1, calls);

        Assert.AreSame(expected, await cache.GetAsync("99201"));

        Assert.AreEqual(2, calls);
        Assert.AreEqual(2, cache.Misses);
        Assert.AreEqual(1, cache.Hits);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CallerCancellationDoesNotCancelSharedLookup(bool useConcurrent)
    {
        TaskCompletionSource<Location> gate =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        int calls = 0;

        DelegateZipLookup lookup = new((_, token) =>
        {
            Interlocked.Increment(ref calls);
            return gate.Task.WaitAsync(token);
        });

        IZipLookupCache cache = CreateCache(lookup, useConcurrent);

        using CancellationTokenSource cancellation = new();

        Location expected = new("Spokane", "WA");

        Task<Location> first =
            cache.GetAsync("99201", cancellation.Token);

        Task<Location> second = cache.GetAsync("99201");

        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => first);

        Assert.IsFalse(second.IsCompleted);
        Assert.AreEqual(1, calls);

        gate.SetResult(expected);

        Assert.AreSame(expected, await second);
        Assert.AreSame(expected, await cache.GetAsync("99201"));

        Assert.AreEqual(1, calls);
        Assert.AreEqual(1, cache.Misses);
        Assert.AreEqual(2, cache.Hits);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CanceledLookupIsNotCached(bool useConcurrent)
    {
        TaskCompletionSource<Location> gate =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        Location expected = new("Spokane", "WA");

        int calls = 0;

        DelegateZipLookup lookup = new((_, _) =>
            Interlocked.Increment(ref calls) == 1
                ? gate.Task
                : Task.FromResult(expected));

        IZipLookupCache cache = CreateCache(lookup, useConcurrent);

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("99201");

        gate.SetCanceled();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => first);

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => second);

        Assert.AreSame(expected, await cache.GetAsync("99201"));

        Assert.AreEqual(2, calls);
        Assert.AreEqual(2, cache.Misses);
        Assert.AreEqual(1, cache.Hits);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AlreadyCanceledRequestDoesNotStartLookup(bool useConcurrent)
    {
        GatedZipLookup lookup = new();
        IZipLookupCache cache = CreateCache(lookup, useConcurrent);

        using CancellationTokenSource cancellation = new();

        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => cache.GetAsync("99201", cancellation.Token));

        Assert.AreEqual(0, lookup.CallCount);
        Assert.AreEqual(0, cache.Misses);
        Assert.AreEqual(0, cache.Hits);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void NullLookupThrowsArgumentNullException(bool useConcurrent)
    {
        ArgumentNullException exception =
            Assert.ThrowsExactly<ArgumentNullException>(
                () => CreateCache(null!, useConcurrent));

        Assert.AreEqual("lookup", exception.ParamName);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task NullZipCodeThrowsArgumentNullException(bool useConcurrent)
    {
        GatedZipLookup lookup = new();
        IZipLookupCache cache = CreateCache(lookup, useConcurrent);

        ArgumentNullException exception =
            await Assert.ThrowsExactlyAsync<ArgumentNullException>(
                () => cache.GetAsync(null!));

        Assert.AreEqual("zipCode", exception.ParamName);
        Assert.AreEqual(0, lookup.CallCount);
    }

    [TestMethod]
    [DataRow("", false)]
    [DataRow("", true)]
    [DataRow(" ", false)]
    [DataRow(" ", true)]
    [DataRow("   ", false)]
    [DataRow("   ", true)]
    [DataRow("\t", false)]
    [DataRow("\t", true)]
    public async Task InvalidZipCodeThrowsArgumentException(string zipCode, bool useConcurrent)
    {
        GatedZipLookup lookup = new();
        IZipLookupCache cache = CreateCache(lookup, useConcurrent);

        ArgumentException exception =
            await Assert.ThrowsExactlyAsync<ArgumentException>(
                () => cache.GetAsync(zipCode));

        Assert.AreEqual("zipCode", exception.ParamName);
        Assert.AreEqual(0, lookup.CallCount);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ConcurrentStressTest(bool useConcurrent)
    {
        const int requestCount = 1000;

        string[] zipCodes =
        [
            "99201",
            "98101",
            "99004",
            "90210",
            "10001"
        ];

        Dictionary<string, Location> locations = new()
        {
            ["99201"] = new("Spokane", "WA"),
            ["98101"] = new("Seattle", "WA"),
            ["99004"] = new("Cheney", "WA"),
            ["90210"] = new("Beverly Hills", "CA"),
            ["10001"] = new("New York", "NY")
        };

        Dictionary<string, GatedZipLookup> lookups =
            zipCodes.ToDictionary(
                zipCode => zipCode,
                _ => new GatedZipLookup());

        DelegateZipLookup lookup = new((zipCode, token) =>
            lookups[zipCode].LookupAsync(zipCode, token));

        IZipLookupCache cache = CreateCache(lookup, useConcurrent);

        TaskCompletionSource allStarted =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        int started = 0;

        Task<Location>[] requests = Enumerable
            .Range(0, requestCount)
            .Select(index => Task.Run(async () =>
            {
                string zipCode = zipCodes[index % zipCodes.Length];

                Task<Location> request = cache.GetAsync(zipCode);

                if (Interlocked.Increment(ref started) == requestCount)
                {
                    allStarted.SetResult();
                }

                return await request;
            }))
            .ToArray();

        await allStarted.Task;

        foreach (string zipCode in zipCodes)
        {
            lookups[zipCode].Complete(locations[zipCode]);
        }

        Location[] results = await Task.WhenAll(requests);

        foreach (string zipCode in zipCodes)
        {
            Assert.AreEqual(1, lookups[zipCode].CallCount);
        }

        for (int index = 0; index < requestCount; index++)
        {
            string zipCode = zipCodes[index % zipCodes.Length];

            Assert.AreSame(locations[zipCode], results[index]);
        }

        Assert.AreEqual(zipCodes.Length, cache.Misses);
        Assert.AreEqual(requestCount - zipCodes.Length, cache.Hits);
        Assert.AreEqual(requestCount, cache.Hits + cache.Misses);
    }
}
