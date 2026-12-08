namespace Assignment.Tests;

[TestClass]
public class ZipCacheTests
{
    [TestMethod]
    public void Constructor_NullArgument_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new ZipCache(null!));
    }

    [TestMethod]
    public async Task GetAsync_CalledConcurrently_OneLookup()
    {
        FakeZipLookup fakeZipLookup = new();
        ZipCache zipCache = new(fakeZipLookup);

        Task<Location> task1 = Task.Run(() => zipCache.GetAsync("12345", CancellationToken.None));
        Task<Location> task2 = Task.Run(() => zipCache.GetAsync("12345", CancellationToken.None));

        await fakeZipLookup.Complete();

        var finished = await Task.WhenAll(task1, task2);

        Assert.HasCount(2, finished);
        Assert.AreEqual(1, fakeZipLookup.CallCount);
        Assert.AreEqual(1, zipCache.Misses);
        Assert.AreEqual(1, zipCache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_ConcurrentLookupsForDifferentZips_DoNotWaitOnEachOther()
    {
        const string zipA = "99212", zipB = "99004";
        Location a = new("Spokane", "WA"), b = new("Cheney", "WA");

        MultipleGatesFakeZipLookup lookup = new();
        ZipCache zipCache = new(lookup);

        Task<Location> taskA = zipCache.GetAsync(zipA, CancellationToken.None);
        Task<Location> taskB = zipCache.GetAsync(zipB, CancellationToken.None);

        Assert.IsTrue(lookup.TryComplete(zipB, b));
        Assert.AreSame(b, await taskB);

        Assert.IsTrue(lookup.IsInFlight(zipA));
        Assert.IsFalse(lookup.IsInFlight(zipB));

        Assert.IsTrue(lookup.TryComplete(zipA, a));
        Assert.AreSame(a, await taskA);

        Assert.AreEqual(2, zipCache.Misses);
        Assert.AreEqual(0, zipCache.Hits);
        Assert.AreEqual(1, lookup.CallCounts[zipA]);
        Assert.AreEqual(1, lookup.CallCounts[zipB]);
    }

}