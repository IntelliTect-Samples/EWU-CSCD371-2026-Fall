namespace Assignment.Tests;

[TestClass]
public sealed class ZipLookupCacheTests
{
    public TestContext TestContext { get; set; } = null!;

    // Caching and concurrency

    [TestMethod]
    public async Task SameZip_ConcurrentRequests_OnlyOneLookup()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);
        Location expected = new("Spokane", "WA");

        Task<Location> first = cache.GetAsync(
            "99201", TestContext.CancellationToken);

        Task<Location> second = cache.GetAsync(
            "99201", TestContext.CancellationToken);

        lookup.Complete("99201", expected);

        Location[] results = await Task.WhenAll(first, second);

        Assert.AreEqual(1, lookup.GetCallCount("99201"));
        Assert.AreSame(expected, results[0]);
        Assert.AreSame(expected, results[1]);
        Assert.AreEqual(1, cache.Hits);
        Assert.AreEqual(1, cache.Misses);
    }

    [TestMethod]
    public async Task SameZip_ManyCallers_ReceiveSameResult()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);
        Location expected = new("Spokane", "WA");

        Task<Location>[] requests =
        [
            .. Enumerable.Range(0, 10)
                .Select(_ => cache.GetAsync(
                    "99201", TestContext.CancellationToken))
        ];

        lookup.Complete("99201", expected);

        Location[] results = await Task.WhenAll(requests);

        foreach (Location result in results)
        {
            Assert.AreSame(expected, result);
        }

        Assert.AreEqual(1, lookup.GetCallCount("99201"));
        Assert.AreEqual(9, cache.Hits);
        Assert.AreEqual(1, cache.Misses);
    }

    [TestMethod]
    public async Task DifferentZips_RequestsRunIndependently()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

        Location spokane = new("Spokane", "WA");
        Location cheney = new("Cheney", "WA");

        Task<Location> first = cache.GetAsync(
            "99201", TestContext.CancellationToken);

        Task<Location> second = cache.GetAsync(
            "99004", TestContext.CancellationToken);

        lookup.Complete("99004", cheney);

        Assert.AreSame(cheney, await second);
        Assert.IsFalse(first.IsCompleted);

        lookup.Complete("99201", spokane);

        Assert.AreSame(spokane, await first);
        Assert.AreEqual(1, lookup.GetCallCount("99201"));
        Assert.AreEqual(1, lookup.GetCallCount("99004"));
        Assert.AreEqual(0, cache.Hits);
        Assert.AreEqual(2, cache.Misses);
    }

    [TestMethod]
    public async Task CompletedLookup_ResultIsCached()
    {
        Location expected = new("Spokane", "WA");

        DelegateZipLookup lookup = new(
            _ => Task.FromResult(expected));

        ZipLookupCache cache = new(lookup);

        Location first = await cache.GetAsync(
            "99201", TestContext.CancellationToken);

        Location second = await cache.GetAsync(
            "99201", TestContext.CancellationToken);

        Assert.AreSame(expected, first);
        Assert.AreSame(expected, second);
        Assert.AreEqual(1, lookup.CallCount);
        Assert.AreEqual(1, cache.Hits);
        Assert.AreEqual(1, cache.Misses);
    }

    // Cache statistics

    [TestMethod]
    public void NewCache_HasZeroHitsAndMisses()
    {
        ZipLookupCache cache = new(new GatedZipLookup());

        Assert.AreEqual(0, cache.Hits);
        Assert.AreEqual(0, cache.Misses);
    }

    [TestMethod]
    public async Task InProgressRequests_CountAsHits()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

        Task<Location> first = cache.GetAsync(
            "99201", TestContext.CancellationToken);

        Task<Location> second = cache.GetAsync(
            "99201", TestContext.CancellationToken);

        Task<Location> third = cache.GetAsync(
            "99201", TestContext.CancellationToken);

        Assert.AreEqual(2, cache.Hits);
        Assert.AreEqual(1, cache.Misses);
        Assert.AreEqual(1, lookup.GetCallCount("99201"));

        lookup.Complete("99201", new Location("Spokane", "WA"));

        await Task.WhenAll(first, second, third);
    }

    // Exception handling

    [TestMethod]
    public async Task FailedLookup_AllCallersReceiveSameException()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

        InvalidOperationException expected =
            new("ZIP lookup failed.");

        Task<Location> first = cache.GetAsync(
            "99201", TestContext.CancellationToken);

        Task<Location> second = cache.GetAsync(
            "99201", TestContext.CancellationToken);

        lookup.Fail("99201", expected);

        InvalidOperationException firstException =
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                () => first);

        InvalidOperationException secondException =
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                () => second);

        Assert.AreSame(expected, firstException);
        Assert.AreSame(expected, secondException);
        Assert.AreEqual(1, lookup.GetCallCount("99201"));
        Assert.AreEqual(1, cache.Hits);
        Assert.AreEqual(1, cache.Misses);
    }

    [TestMethod]
    public async Task FailedLookup_CanBeRetried()
    {
        int attempts = 0;
        Location expected = new("Spokane", "WA");

        DelegateZipLookup lookup = new(_ =>
            Interlocked.Increment(ref attempts) == 1
                ? Task.FromException<Location>(
                    new InvalidOperationException("Lookup failed."))
                : Task.FromResult(expected));

        ZipLookupCache cache = new(lookup);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => cache.GetAsync(
                "99201", TestContext.CancellationToken));

        Location retry = await cache.GetAsync(
            "99201", TestContext.CancellationToken);

        Location cached = await cache.GetAsync(
            "99201", TestContext.CancellationToken);

        Assert.AreSame(expected, retry);
        Assert.AreSame(expected, cached);
        Assert.AreEqual(2, lookup.CallCount);
        Assert.AreEqual(1, cache.Hits);
        Assert.AreEqual(2, cache.Misses);
    }

    [TestMethod]
    public async Task SynchronousException_CanBeRetried()
    {
        int attempts = 0;
        Location expected = new("Spokane", "WA");

        InvalidOperationException failure =
            new("Synchronous lookup failure.");

        DelegateZipLookup lookup = new(_ =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                throw failure;
            }

            return Task.FromResult(expected);
        });

        ZipLookupCache cache = new(lookup);

        InvalidOperationException actual =
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                () => cache.GetAsync(
                    "99201", TestContext.CancellationToken));

        Assert.AreSame(failure, actual);

        Assert.AreSame(expected, await cache.GetAsync(
            "99201", TestContext.CancellationToken));

        Assert.AreEqual(2, lookup.CallCount);
        Assert.AreEqual(0, cache.Hits);
        Assert.AreEqual(2, cache.Misses);
    }

    [TestMethod]
    public async Task SynchronousException_DoesNotBlockOtherRequests()
    {
        Location expected = new("Cheney", "WA");

        InvalidOperationException failure =
            new("Synchronous lookup failure.");

        TaskCompletionSource started = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        using ManualResetEventSlim release = new(false);

        DelegateZipLookup lookup = new(zipCode =>
        {
            if (zipCode == "99201")
            {
                started.SetResult();

                if (!release.Wait(
                    TimeSpan.FromSeconds(20),
                    TestContext.CancellationToken))
                {
                    throw new TimeoutException();
                }

                throw failure;
            }

            return Task.FromResult(expected);
        });

        ZipLookupCache cache = new(lookup);

        Task<Location> first = Task.Run(
            () => cache.GetAsync(
                "99201", TestContext.CancellationToken),
            TestContext.CancellationToken);

        Task<Location>[] otherRequests;

        try
        {
            await started.Task.WaitAsync(
                TimeSpan.FromSeconds(5),
                TestContext.CancellationToken);

            otherRequests = await Task.Run(() => new[]
            {
                cache.GetAsync(
                    "99201", TestContext.CancellationToken),

                cache.GetAsync(
                    "99004", TestContext.CancellationToken)

            }, TestContext.CancellationToken)
                .WaitAsync(
                    TimeSpan.FromSeconds(5),
                    TestContext.CancellationToken);

            Assert.AreSame(expected, await otherRequests[1]);
            Assert.IsFalse(otherRequests[0].IsCompleted);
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
                () => otherRequests[0]);

        Assert.AreSame(failure, firstException);
        Assert.AreSame(failure, secondException);
        Assert.AreEqual(2, lookup.CallCount);
        Assert.AreEqual(1, cache.Hits);
        Assert.AreEqual(2, cache.Misses);
    }

    // Argument validation

    [TestMethod]
    public void Constructor_NullLookup_ThrowsArgumentNullException()
    {
        ArgumentNullException exception =
            Assert.ThrowsExactly<ArgumentNullException>(
                () => new ZipLookupCache(null!));

        Assert.AreEqual("lookup", exception.ParamName);
    }

    [TestMethod]
    public async Task NullZip_ThrowsArgumentNullException()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

        ArgumentNullException exception =
            await Assert.ThrowsExactlyAsync<ArgumentNullException>(
                () => cache.GetAsync(
                    null!, TestContext.CancellationToken));

        Assert.AreEqual("zipCode", exception.ParamName);
        Assert.AreEqual(0, cache.Hits);
        Assert.AreEqual(0, cache.Misses);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("\t")]
    public async Task InvalidZip_ThrowsArgumentException(string zipCode)
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

        ArgumentException exception =
            await Assert.ThrowsExactlyAsync<ArgumentException>(
                () => cache.GetAsync(
                    zipCode, TestContext.CancellationToken));

        Assert.AreEqual("zipCode", exception.ParamName);
        Assert.AreEqual(0, lookup.GetCallCount(zipCode));
        Assert.AreEqual(0, cache.Hits);
        Assert.AreEqual(0, cache.Misses);
    }

    // Cancellation

    [TestMethod]
    public async Task OneCallerCancels_OtherCallerReceivesResult()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);
        Location expected = new("Spokane", "WA");

        using CancellationTokenSource cancellation =
            CancellationTokenSource.CreateLinkedTokenSource(
                TestContext.CancellationToken);

        Task<Location> first =
            cache.GetAsync("99201", cancellation.Token);

        Task<Location> second = cache.GetAsync(
            "99201", TestContext.CancellationToken);

        await cancellation.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => first);

        Assert.IsFalse(second.IsCompleted);

        lookup.Complete("99201", expected);

        Assert.AreSame(expected, await second);
        Assert.AreEqual(1, lookup.GetCallCount("99201"));
        Assert.AreEqual(1, cache.Hits);
        Assert.AreEqual(1, cache.Misses);
    }

    [TestMethod]
    public async Task AllCallersCancel_SharedLookupContinues()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);
        Location expected = new("Spokane", "WA");

        using CancellationTokenSource cancellation =
            CancellationTokenSource.CreateLinkedTokenSource(
                TestContext.CancellationToken);

        Task<Location> first =
            cache.GetAsync("99201", cancellation.Token);

        Task<Location> second =
            cache.GetAsync("99201", cancellation.Token);

        await cancellation.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => first);

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => second);

        Task<Location> later = cache.GetAsync(
            "99201", TestContext.CancellationToken);

        lookup.Complete("99201", expected);

        Assert.AreSame(expected, await later);

        Assert.AreSame(expected, await cache.GetAsync(
            "99201", TestContext.CancellationToken));

        Assert.AreEqual(1, lookup.GetCallCount("99201"));
        Assert.AreEqual(3, cache.Hits);
        Assert.AreEqual(1, cache.Misses);
    }

    [TestMethod]
    public async Task AlreadyCanceledToken_DoesNotStartLookup()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

        CancellationToken cancellation = new(canceled: true);

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => cache.GetAsync("99201", cancellation));

        Assert.AreEqual(0, lookup.GetCallCount("99201"));
        Assert.AreEqual(0, cache.Hits);
        Assert.AreEqual(0, cache.Misses);
    }

    [TestMethod]
    public async Task CanceledLookup_IsNotCached()
    {
        int attempts = 0;
        Location expected = new("Spokane", "WA");

        TaskCompletionSource<Location> gate = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        DelegateZipLookup lookup = new(_ =>
            Interlocked.Increment(ref attempts) == 1
                ? gate.Task
                : Task.FromResult(expected));

        ZipLookupCache cache = new(lookup);

        Task<Location> first = cache.GetAsync(
            "99201", TestContext.CancellationToken);

        Task<Location> second = cache.GetAsync(
            "99201", TestContext.CancellationToken);

        gate.SetCanceled(new CancellationToken(canceled: true));

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => first);

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => second);

        Assert.AreSame(expected, await cache.GetAsync(
            "99201", TestContext.CancellationToken));

        Assert.AreSame(expected, await cache.GetAsync(
            "99201", TestContext.CancellationToken));

        Assert.AreEqual(2, lookup.CallCount);
        Assert.AreEqual(2, cache.Hits);
        Assert.AreEqual(2, cache.Misses);
    }

    // Stress testing

    [TestMethod]
    public async Task StressTest_ConcurrentRequests_OneLookupPerZip()
    {
        const int requestCount = 2000;

        Dictionary<string, Location> locations = new()
        {
            ["99201"] = new("Spokane", "WA"),
            ["99004"] = new("Cheney", "WA"),
            ["98101"] = new("Seattle", "WA"),
            ["83854"] = new("Post Falls", "ID"),
            ["97201"] = new("Portland", "OR")
        };

        string[] zipCodes = [.. locations.Keys];

        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

        Task<(string Zip, Task<Location> PendingTask)>[] requests =
        [
            .. Enumerable.Range(0, requestCount)
                .Select(index => Task.Run(() =>
                {
                    string zip = zipCodes[index % zipCodes.Length];

                    return (
                        Zip: zip,
                        PendingTask: cache.GetAsync(
                            zip, TestContext.CancellationToken));

                }, TestContext.CancellationToken))
        ];

        (string Zip, Task<Location> PendingTask)[] pending =
            await Task.WhenAll(requests);

        foreach (string zipCode in zipCodes)
        {
            lookup.Complete(zipCode, locations[zipCode]);
        }

        foreach ((string zip, Task<Location> pendingTask) in pending)
        {
            Assert.AreSame(locations[zip], await pendingTask);
        }

        foreach (string zipCode in zipCodes)
        {
            Assert.AreEqual(1, lookup.GetCallCount(zipCode));
        }

        Assert.AreEqual(zipCodes.Length, cache.Misses);
        Assert.AreEqual(requestCount - zipCodes.Length, cache.Hits);
        Assert.AreEqual(requestCount, cache.Hits + cache.Misses);
    }
}