namespace Assignment.Tests;

[TestClass]
public class ZipLookupCacheTests
{
    [TestMethod]
    public async Task ConcurrentRequestsForSameZipPerformOneLookup()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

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
    public async Task CompletedLookupIsCached()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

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
    public async Task InFlightRequestsCountAsHits()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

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
    public async Task DifferentZipCodesDoNotWaitForEachOther()
    {
        GatedZipLookup spokaneLookup = new();
        GatedZipLookup seattleLookup = new();

        DelegateZipLookup lookup = new((zipCode, token) =>
            zipCode == "99201"
                ? spokaneLookup.LookupAsync(zipCode, token)
                : seattleLookup.LookupAsync(zipCode, token));

        ZipLookupCache cache = new(lookup);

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
    public async Task FailedLookupSharesExceptionAndAllowsRetry()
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

        ZipLookupCache cache = new(lookup);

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
    public async Task AlreadyFaultedTaskIsNotCached()
    {
        Location expected = new("Spokane", "WA");

        InvalidOperationException failure =
            new("ZIP lookup failed.");

        int calls = 0;

        DelegateZipLookup lookup = new((_, _) =>
            Interlocked.Increment(ref calls) == 1
                ? Task.FromException<Location>(failure)
                : Task.FromResult(expected));

        ZipLookupCache cache = new(lookup);

        InvalidOperationException exception =
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                () => cache.GetAsync("99201"));

        Assert.AreSame(failure, exception);

        Assert.AreSame(expected, await cache.GetAsync("99201"));
        Assert.AreEqual(2, calls);
        Assert.AreEqual(2, cache.Misses);
    }

    [TestMethod]
    public async Task SynchronousExceptionDoesNotLeaveWaitersHanging()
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

        ZipLookupCache cache = new(lookup);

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
    public async Task CallerCancellationDoesNotCancelSharedLookup()
    {
        TaskCompletionSource<Location> gate =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        int calls = 0;

        DelegateZipLookup lookup = new((_, token) =>
        {
            Interlocked.Increment(ref calls);
            return gate.Task.WaitAsync(token);
        });

        ZipLookupCache cache = new(lookup);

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
    public async Task CanceledLookupIsNotCached()
    {
        TaskCompletionSource<Location> gate =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        Location expected = new("Spokane", "WA");

        int calls = 0;

        DelegateZipLookup lookup = new((_, _) =>
            Interlocked.Increment(ref calls) == 1
                ? gate.Task
                : Task.FromResult(expected));

        ZipLookupCache cache = new(lookup);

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
    public async Task AlreadyCanceledRequestDoesNotStartLookup()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

        using CancellationTokenSource cancellation = new();

        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => cache.GetAsync("99201", cancellation.Token));

        Assert.AreEqual(0, lookup.CallCount);
        Assert.AreEqual(0, cache.Misses);
        Assert.AreEqual(0, cache.Hits);
    }

    [TestMethod]
    public void NullLookupThrowsArgumentNullException()
    {
        ArgumentNullException exception =
            Assert.ThrowsExactly<ArgumentNullException>(
                () => new ZipLookupCache(null!));

        Assert.AreEqual("lookup", exception.ParamName);
    }

    [TestMethod]
    public async Task NullZipCodeThrowsArgumentNullException()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

        ArgumentNullException exception =
            await Assert.ThrowsExactlyAsync<ArgumentNullException>(
                () => cache.GetAsync(null!));

        Assert.AreEqual("zipCode", exception.ParamName);
        Assert.AreEqual(0, lookup.CallCount);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(" ")]
    [DataRow("   ")]
    [DataRow("\t")]
    public async Task InvalidZipCodeThrowsArgumentException(string zipCode)
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

        ArgumentException exception =
            await Assert.ThrowsExactlyAsync<ArgumentException>(
                () => cache.GetAsync(zipCode));

        Assert.AreEqual("zipCode", exception.ParamName);
        Assert.AreEqual(0, lookup.CallCount);
    }

    [TestMethod]
    public async Task ConcurrentStressTest()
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

        ZipLookupCache cache = new(lookup);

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