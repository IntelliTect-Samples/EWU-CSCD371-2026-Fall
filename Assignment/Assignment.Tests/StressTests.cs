namespace Assignment.Tests;

[TestClass]
public sealed class StressTests
{
    private const int RequestCount = 2_000;
    private const int ZipCodeCount = 10;

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsync_ManyConcurrentRequestsFromManyThreads_OneLookupPerZipAndStatisticsAddUp(CacheKind kind)
    {
        FakeZipLookup lookup = new();
        IZipCache cache = CacheImplementations.Create(kind, lookup);
        string[] zipCodes = [.. Enumerable.Range(0, ZipCodeCount).Select(i => $"9920{i}")];
        Location[] expected = [.. zipCodes.Select(zipCode => new Location($"City {zipCode}", "WA"))];

        // Every request waits on one start signal, then runs on a thread-pool thread, so the
        // requests pile up on the cache at the same moment. The lookups stay gated until every
        // request has been made, so all of them overlap with an in-flight lookup.
        TaskCompletionSource start = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<Task<Location>>[] issued =
        [
            .. Enumerable.Range(0, RequestCount).Select(i => Task.Run(async () =>
            {
                await start.Task.ConfigureAwait(false);
                return cache.GetAsync(zipCodes[i % ZipCodeCount]);
            })),
        ];

        start.SetResult();
        Task<Location>[] requests = await Task.WhenAll(issued);

        for (int z = 0; z < ZipCodeCount; z++)
        {
            Assert.AreEqual(1, lookup.CallsFor(zipCodes[z]));
            lookup.Complete(zipCodes[z], expected[z]);
        }

        Location[] results = await Task.WhenAll(requests);

        Assert.AreEqual(ZipCodeCount, lookup.Calls);
        Assert.AreEqual((long)ZipCodeCount, cache.Misses);
        Assert.AreEqual((long)(RequestCount - ZipCodeCount), cache.Hits);
        Assert.AreEqual((long)RequestCount, cache.Hits + cache.Misses);
        for (int i = 0; i < RequestCount; i++)
        {
            Assert.AreSame(expected[i % ZipCodeCount], results[i]);
        }
    }
}
