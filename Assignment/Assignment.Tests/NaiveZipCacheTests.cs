namespace Assignment.Tests;

[TestClass]
public sealed class NaiveZipCacheTests
{
    [TestMethod]
    public async Task GetAsync_ConcurrentRequestsForSameZip_CallsLookupOnce()
    {
        GatedZipLookup lookup = new();
        NaiveZipCache cache = new(lookup);
        Location spokane = new("Spokane", "WA");

        Task<Location> task1 = cache.GetAsync("99201");
        Task<Location> task2 = cache.GetAsync("99201");

        lookup.Gate.SetResult(spokane);
        Location[] results = await Task.WhenAll(task1, task2);

        Assert.AreEqual(1, lookup.CallCount);
        Assert.AreSame(results[0], results[1]);
    }
}