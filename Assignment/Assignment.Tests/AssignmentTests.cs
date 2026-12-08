namespace Assignment.Tests;

[TestClass]
public sealed class NaiveZipCacheTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task SameZip_ConcurrentRequests_CauseDuplicateLookups()
    {
        GatedZipLookup lookup = new();
        NaiveZipCache cache = new(lookup);

        Location expected = new("Cheney", "WA");

        Task<Location> first = cache.GetAsync(
            "99004", TestContext.CancellationToken);

        Task<Location> second = cache.GetAsync(
            "99004", TestContext.CancellationToken);

        lookup.Complete("99004", expected);

        Location[] results = await Task.WhenAll(first, second);

        Assert.AreEqual(2, lookup.GetCallCount("99004"));
        Assert.AreSame(expected, results[0]);
        Assert.AreSame(expected, results[1]);
    }
}