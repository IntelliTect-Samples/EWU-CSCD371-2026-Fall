namespace Assignment.Tests;

[TestClass]
public class FirstBugsTester
{
    [TestMethod]
    public async Task GetAsync_SameZipConcurrently_CallsLookupOnce()
    {
        var lookup = new GatedZipLookup();

        var cache = new ZipLookupCache(lookup);

        Task<Location> first =
            cache.GetAsync("99201");

        Task<Location> second =
            cache.GetAsync("99201");

        // Failed against NaiveZipCache (both requests missed); passes against the fixed cache.
        Assert.AreEqual(1, lookup.Calls);

        lookup.Complete(
            new Location("Spokane", "WA"));

        await Task.WhenAll(first, second);
    }
    [TestMethod]
    public async Task ConcurrentSameZip_PerformsOneLookup()
    {
        var lookup = new GatedZipLookup();

        var cache = new ZipLookupCache(lookup);

        var first = cache.GetAsync("99201");
        var second = cache.GetAsync("99201");

        Assert.AreEqual(1, lookup.Calls);

        lookup.Complete(
            new Location("Spokane", "WA"));

        await Task.WhenAll(first, second);

        Assert.AreEqual(1, cache.Misses);
        Assert.AreEqual(1, cache.Hits);
    }
    [TestMethod]
    public async Task FirstRequest_IsMiss()
    {
        var lookup = new GatedZipLookup();
        var cache = new ZipLookupCache(lookup);

        var task = cache.GetAsync("99201");

        Assert.AreEqual(1, cache.Misses);
        Assert.AreEqual(0, cache.Hits);

        lookup.Complete(new Location("Spokane", "WA"));

        await task;
    }
    [TestMethod]
    public async Task ExistingEntry_IsHit()
    {
        var lookup = new GatedZipLookup();
        var cache = new ZipLookupCache(lookup);

        var task1 = cache.GetAsync("99201");
        var task2 = cache.GetAsync("99201");

        Assert.AreEqual(1, cache.Misses);
        Assert.AreEqual(1, cache.Hits);

        lookup.Complete(new Location("Spokane", "WA"));

        await Task.WhenAll(task1, task2);
    }
}
