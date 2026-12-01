namespace Assignment.Tests;

[TestClass]
public sealed class ZipLookupCacheTests
{
    private static readonly Location Spokane = new("Spokane", "WA");
    private static readonly Location Seattle = new("Seattle", "WA");

    [TestMethod]
    public async Task GetAsync_ConcurrentRequestsForSameZip_CallsLookupOnce()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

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
        ZipLookupCache cache = new(lookup);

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
        ZipLookupCache cache = new(lookup);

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
        ZipLookupCache cache = new(lookup);
        lookup.GateFor("99201").SetResult(Spokane);

        Location first = await cache.GetAsync("99201");
        Location second = await cache.GetAsync("99201");

        Assert.AreSame(first, second);
        Assert.AreEqual(1, lookup.CallCount);
    }

    [TestMethod]
    public void NewCache_HasZeroHitsAndMisses()
    {
        ZipLookupCache cache = new(new GatedZipLookup());

        Assert.AreEqual(0, cache.Hits);
        Assert.AreEqual(0, cache.Misses);
    }

    [TestMethod]
    public async Task GetAsync_RequestsWhileLookupInFlight_CountAsHits()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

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
        ZipLookupCache cache = new(lookup);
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
        ZipLookupCache cache = new(lookup);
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
        ZipLookupCache cache = new(lookup);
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
        ZipLookupCache cache = new(lookup);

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
        ZipLookupCache cache = new(lookup);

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
        ZipLookupCache cache = new(lookup);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => cache.GetAsync("99201"));

        Assert.AreSame(Spokane, await cache.GetAsync("99201"));
        Assert.AreEqual(2, lookup.CallCount);
    }

    [TestMethod]
    public void Constructor_NullLookup_ThrowsWithParamName()
    {
        ArgumentNullException ex = Assert.ThrowsExactly<ArgumentNullException>(() => new ZipLookupCache(null!));
        Assert.AreEqual("lookup", ex.ParamName);
    }

    [TestMethod]
    public void GetAsync_NullZip_ThrowsArgumentNullException()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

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
        ZipLookupCache cache = new(lookup);

        ArgumentException ex = Assert.ThrowsExactly<ArgumentException>(() => cache.GetAsync(zipCode));

        Assert.AreEqual("zipCode", ex.ParamName);
        Assert.AreEqual(0, lookup.CallCount);
        Assert.AreEqual(0, cache.Misses + cache.Hits);
    }
}
