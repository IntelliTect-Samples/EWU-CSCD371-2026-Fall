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
}
