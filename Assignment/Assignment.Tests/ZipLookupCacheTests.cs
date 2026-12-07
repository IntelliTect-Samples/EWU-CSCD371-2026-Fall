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
}