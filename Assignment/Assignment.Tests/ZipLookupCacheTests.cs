namespace Assignment.Tests;

/// <summary>Tests that every <see cref="IZipCache"/> implementation must pass.</summary>
public abstract class ZipCacheContractTests
{
    private static readonly Location Spokane = new("Spokane", "WA");
    private static readonly Location Seattle = new("Seattle", "WA");

    protected abstract IZipCache CreateCache(IZipLookup lookup);

    [TestMethod]
    public async Task GetAsync_ConcurrentRequestsForSameZip_CallsLookupOnce()
    {
        GatedZipLookup lookup = new();
        IZipCache cache = CreateCache(lookup);

        Task<Location> task1 = cache.GetAsync("99201");
        Task<Location> task2 = cache.GetAsync("99201");

        lookup.GateFor("99201").SetResult(Spokane);
        Location[] results = await Task.WhenAll(task1, task2);

        Assert.AreEqual(1, lookup.CallCount);
        Assert.AreSame(results[0], results[1]);
    }

    [TestMethod]
    public async Task GetAsync_ManyConcurrentCallers_AllReceiveSameResult()
    {
        GatedZipLookup lookup = new();
        IZipCache cache = CreateCache(lookup);

        Task<Location>[] tasks = [.. Enumerable.Range(0, 10).Select(_ => cache.GetAsync("99201"))];

        lookup.GateFor("99201").SetResult(Spokane);
        Location[] results = await Task.WhenAll(tasks);

        Assert.AreEqual(1, lookup.CallCount);
        Assert.IsTrue(results.All(result => ReferenceEquals(result, Spokane)));
    }

    [TestMethod]
    public async Task GetAsync_DifferentZips_DoNotWaitOnEachOther()
    {
        GatedZipLookup lookup = new();
        IZipCache cache = CreateCache(lookup);

        Task<Location> spokaneTask = cache.GetAsync("99201");
        Task<Location> seattleTask = cache.GetAsync("98101");

        // Only open Seattle's gate; Spokane stays blocked.
        lookup.GateFor("98101").SetResult(Seattle);

        Assert.AreSame(Seattle, await seattleTask);
        Assert.IsFalse(spokaneTask.IsCompleted);
        Assert.AreEqual(2, lookup.CallCount);

        lookup.GateFor("99201").SetResult(Spokane);
        Assert.AreSame(Spokane, await spokaneTask);
    }

    [TestMethod]
    public async Task GetAsync_AfterLookupCompletes_ReturnsCachedWithoutNewLookup()
    {
        GatedZipLookup lookup = new();
        IZipCache cache = CreateCache(lookup);
        lookup.GateFor("99201").SetResult(Spokane);

        Location first = await cache.GetAsync("99201");
        Location second = await cache.GetAsync("99201");

        Assert.AreSame(first, second);
        Assert.AreEqual(1, lookup.CallCount);
    }

    [TestMethod]
    public void NewCache_HasZeroHitsAndMisses()
    {
        IZipCache cache = CreateCache(new GatedZipLookup());

        Assert.AreEqual(0, cache.Hits);
        Assert.AreEqual(0, cache.Misses);
    }

    [TestMethod]
    public async Task GetAsync_RequestsWhileLookupInFlight_CountAsHits()
    {
        GatedZipLookup lookup = new();
        IZipCache cache = CreateCache(lookup);

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("99201");
        Task<Location> third = cache.GetAsync("99201");

        // Checked before the gate opens: in-flight requests are already hits.
        Assert.AreEqual(1, cache.Misses);
        Assert.AreEqual(2, cache.Hits);

        lookup.GateFor("99201").SetResult(Spokane);
        await Task.WhenAll(first, second, third);
    }

    [TestMethod]
    public async Task GetAsync_RequestAfterLookupCompletes_CountsAsHit()
    {
        GatedZipLookup lookup = new();
        IZipCache cache = CreateCache(lookup);
        lookup.GateFor("99201").SetResult(Spokane);

        await cache.GetAsync("99201");
        await cache.GetAsync("99201");

        Assert.AreEqual(1, cache.Misses);
        Assert.AreEqual(1, cache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_DifferentZips_EachCountAsMiss()
    {
        GatedZipLookup lookup = new();
        IZipCache cache = CreateCache(lookup);
        lookup.GateFor("99201").SetResult(Spokane);
        lookup.GateFor("98101").SetResult(Seattle);

        await cache.GetAsync("99201");
        await cache.GetAsync("98101");

        Assert.AreEqual(2, cache.Misses);
        Assert.AreEqual(0, cache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_LookupFaults_AllWaitersGetSameUnwrappedException()
    {
        GatedZipLookup lookup = new();
        IZipCache cache = CreateCache(lookup);
        InvalidOperationException expected = new("lookup failed");

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("99201");

        lookup.GateFor("99201").SetException(expected);

        InvalidOperationException firstEx = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => first);
        InvalidOperationException secondEx = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => second);
        Assert.AreSame(expected, firstEx);
        Assert.AreSame(expected, secondEx);
        Assert.AreEqual(1, lookup.CallCount);
    }

    [TestMethod]
    public async Task GetAsync_LookupThrowsSynchronously_TaskFaultsInsteadOfHanging()
    {
        InvalidOperationException expected = new("thrown before returning a task");
        DelegateZipLookup lookup = new(_ => throw expected);
        IZipCache cache = CreateCache(lookup);

        Task<Location> task = cache.GetAsync("99201");

        Assert.IsTrue(task.IsFaulted);
        InvalidOperationException actual = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => task);
        Assert.AreSame(expected, actual);
    }

    [TestMethod]
    public async Task GetAsync_AfterFaultedLookup_RetriesAndCachesSuccess()
    {
        int calls = 0;
        DelegateZipLookup lookup = new(_ => ++calls == 1
            ? Task.FromException<Location>(new InvalidOperationException("first try fails"))
            : Task.FromResult(Spokane));
        IZipCache cache = CreateCache(lookup);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => cache.GetAsync("99201"));
        Location retry = await cache.GetAsync("99201");
        Location cached = await cache.GetAsync("99201");

        Assert.AreSame(Spokane, retry);
        Assert.AreSame(Spokane, cached);
        Assert.AreEqual(2, lookup.CallCount);
        Assert.AreEqual(2, cache.Misses);
        Assert.AreEqual(1, cache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_AfterSynchronousThrow_RetriesLookup()
    {
        int calls = 0;
        DelegateZipLookup lookup = new(_ => ++calls == 1
            ? throw new InvalidOperationException("first try throws")
            : Task.FromResult(Spokane));
        IZipCache cache = CreateCache(lookup);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => cache.GetAsync("99201"));

        Assert.AreSame(Spokane, await cache.GetAsync("99201"));
        Assert.AreEqual(2, lookup.CallCount);
    }

    [TestMethod]
    public void Constructor_NullLookup_ThrowsWithParamName()
    {
        ArgumentNullException ex = Assert.ThrowsExactly<ArgumentNullException>(() => CreateCache(null!));
        Assert.AreEqual("lookup", ex.ParamName);
    }

    [TestMethod]
    public void GetAsync_NullZip_ThrowsArgumentNullException()
    {
        GatedZipLookup lookup = new();
        IZipCache cache = CreateCache(lookup);

        ArgumentNullException ex = Assert.ThrowsExactly<ArgumentNullException>(() => cache.GetAsync(null!));

        Assert.AreEqual("zipCode", ex.ParamName);
        Assert.AreEqual(0, lookup.CallCount);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    public void GetAsync_EmptyOrWhiteSpaceZip_ThrowsArgumentException(string zipCode)
    {
        GatedZipLookup lookup = new();
        IZipCache cache = CreateCache(lookup);

        ArgumentException ex = Assert.ThrowsExactly<ArgumentException>(() => cache.GetAsync(zipCode));

        Assert.AreEqual("zipCode", ex.ParamName);
        Assert.AreEqual(0, lookup.CallCount);
        Assert.AreEqual(0, cache.Misses + cache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_OneWaiterCancels_OthersStillReceiveResult()
    {
        GatedZipLookup lookup = new();
        IZipCache cache = CreateCache(lookup);
        using CancellationTokenSource cts = new();

        Task<Location> starter = cache.GetAsync("99201", cts.Token);
        Task<Location> waiter = cache.GetAsync("99201");
        await cts.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => starter);
        Assert.IsFalse(waiter.IsCompleted);
        lookup.GateFor("99201").SetResult(Spokane);
        Assert.AreSame(Spokane, await waiter);
        Assert.AreEqual(1, lookup.CallCount);
    }

    [TestMethod]
    public async Task GetAsync_AllWaitersCancel_SharedLookupKeepsRunningAndIsCached()
    {
        GatedZipLookup lookup = new();
        IZipCache cache = CreateCache(lookup);
        using CancellationTokenSource cts = new();

        Task<Location> canceled = cache.GetAsync("99201", cts.Token);
        await cts.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => canceled);

        Task<Location> later = cache.GetAsync("99201");
        lookup.GateFor("99201").SetResult(Spokane);

        Assert.AreSame(Spokane, await later);
        Assert.AreEqual(1, lookup.CallCount);
    }

    [TestMethod]
    public async Task GetAsync_AlreadyCanceledToken_DoesNotStartLookup()
    {
        GatedZipLookup lookup = new();
        IZipCache cache = CreateCache(lookup);

        Task<Location> task = cache.GetAsync("99201", new CancellationToken(canceled: true));

        await Assert.ThrowsAsync<OperationCanceledException>(() => task);
        Assert.AreEqual(0, lookup.CallCount);
        Assert.AreEqual(0, cache.Hits + cache.Misses);
    }

    [TestMethod]
    public async Task GetAsync_CanceledLookup_IsNotCached()
    {
        int calls = 0;
        DelegateZipLookup lookup = new(_ => ++calls == 1
            ? Task.FromCanceled<Location>(new CancellationToken(canceled: true))
            : Task.FromResult(Spokane));
        IZipCache cache = CreateCache(lookup);

        await Assert.ThrowsAsync<OperationCanceledException>(() => cache.GetAsync("99201"));

        Assert.AreSame(Spokane, await cache.GetAsync("99201"));
        Assert.AreEqual(2, lookup.CallCount);
    }

    [TestMethod]
    public async Task GetAsync_ThousandsOfConcurrentRequests_OneLookupPerZip()
    {
        const int requestCount = 2000;
        string[] zips = ["99201", "98101", "99004", "97201", "83814"];
        GatedZipLookup lookup = new();
        IZipCache cache = CreateCache(lookup);

        // The tuple stops Task.Run from unwrapping, so we know when every request has been made.
        Task<(string Zip, Task<Location> Result)>[] requests =
        [
            .. Enumerable.Range(0, requestCount).Select(i => Task.Run(() =>
            {
                string zip = zips[i % zips.Length];
                return (zip, cache.GetAsync(zip));
            }))
        ];
        (string Zip, Task<Location> Result)[] pending = await Task.WhenAll(requests);

        foreach (string zip in zips)
        {
            lookup.GateFor(zip).SetResult(new Location(zip, "WA"));
        }

        foreach ((string zip, Task<Location> result) in pending)
        {
            Assert.AreEqual(zip, (await result).City);
        }

        Assert.AreEqual(zips.Length, lookup.CallCount);
        Assert.IsTrue(zips.All(zip => lookup.CallsFor(zip) == 1));
        Assert.AreEqual(zips.Length, cache.Misses);
        Assert.AreEqual(requestCount - zips.Length, cache.Hits);
    }
}

[TestClass]
public sealed class LazyZipLookupCacheTests : ZipCacheContractTests
{
    protected override IZipCache CreateCache(IZipLookup lookup) => new LazyZipLookupCache(lookup);
}

[TestClass]
public sealed class ZipLookupCacheTests : ZipCacheContractTests
{
    private static readonly Location Result = new("Spokane", "WA");

    protected override IZipCache CreateCache(IZipLookup lookup) => new ZipLookupCache(lookup);

    [TestMethod]
    [DataRow(0)]
    [DataRow(-1)]
    public void Constructor_InvalidLimit_ThrowsWithParamName(int limit)
    {
        ArgumentOutOfRangeException ex = Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => new ZipLookupCache(new GatedZipLookup(), limit));

        Assert.AreEqual("maxConcurrentLookups", ex.ParamName);
    }

    [TestMethod]
    public async Task GetAsync_WithLimit_NeverExceedsLookupsInFlight()
    {
        GatedZipLookup lookup = new();
        using ZipLookupCache cache = new(lookup, maxConcurrentLookups: 2);

        Task<Location> first = cache.GetAsync("1");
        Task<Location> second = cache.GetAsync("2");
        Task<Location> third = cache.GetAsync("3");
        Task<Location> fourth = cache.GetAsync("4");
        Assert.AreEqual(2, lookup.CallCount);

        lookup.GateFor("1").SetResult(Result);
        await lookup.StartedFor("3");
        Assert.AreEqual(3, lookup.CallCount);

        lookup.GateFor("2").SetResult(Result);
        await lookup.StartedFor("4");
        Assert.AreEqual(4, lookup.CallCount);

        lookup.GateFor("3").SetResult(Result);
        lookup.GateFor("4").SetResult(Result);
        await Task.WhenAll(first, second, third, fourth);
    }

    [TestMethod]
    public async Task GetAsync_WithLimit_FailedLookupReleasesItsSlot()
    {
        GatedZipLookup lookup = new();
        using ZipLookupCache cache = new(lookup, maxConcurrentLookups: 1);

        Task<Location> failing = cache.GetAsync("1");
        Task<Location> queued = cache.GetAsync("2");
        lookup.GateFor("1").SetException(new InvalidOperationException("boom"));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => failing);

        await lookup.StartedFor("2");
        lookup.GateFor("2").SetResult(Result);
        Assert.AreSame(Result, await queued);
    }

    [TestMethod]
    public async Task Dispose_FailsQueuedLookupsAndLetsRunningOnesFinish()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup, maxConcurrentLookups: 1);
        Task<Location> running = cache.GetAsync("1");
        Task<Location> queued = cache.GetAsync("2");

        cache.Dispose();

        await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => queued);
        lookup.GateFor("1").SetResult(Result);
        Assert.AreSame(Result, await running);
        Assert.AreEqual(1, lookup.CallCount);
    }

    [TestMethod]
    public void Dispose_Twice_IsSafeAndLaterRequestsThrow()
    {
        ZipLookupCache cache = new(new GatedZipLookup());

        cache.Dispose();
        cache.Dispose();

        Assert.ThrowsExactly<ObjectDisposedException>(() => cache.GetAsync("99201"));
    }
}
