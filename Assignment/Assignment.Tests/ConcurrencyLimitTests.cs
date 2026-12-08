namespace Assignment.Tests;

/// <summary>
/// Extra credit: limiting the number of lookups in flight with a <see cref="SemaphoreSlim"/>,
/// and disposing it correctly.
/// Lookups that start later (after the semaphore is released on another thread) are awaited with
/// <see cref="FakeZipLookup.WaitForCallsAsync"/>, never with delays.
/// </summary>
[TestClass]
public sealed class ConcurrencyLimitTests
{
    private static Location LocationFor(string zipCode) => new($"City {zipCode}", "WA");

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsyncMoreZipsThanLimitNeverExceedsLimitAndAllComplete(CacheKind kind)
    {
        FakeZipLookup lookup = new();
        using IZipCache cache = CacheImplementations.Create(kind, lookup, maxConcurrentLookups: 2);
        string[] zipCodes = ["10001", "10002", "10003", "10004"];

        Task<Location>[] requests = [.. zipCodes.Select(zipCode => cache.GetAsync(zipCode))];

        // Only two lookups may start; the other two wait for a free slot.
        Assert.AreEqual(2, lookup.Calls);
        Assert.AreEqual(4L, cache.Misses);

        lookup.Complete(zipCodes[0], LocationFor(zipCodes[0]));
        await lookup.WaitForCallsAsync(3);
        Assert.AreEqual(3, lookup.Calls);

        lookup.Complete(zipCodes[1], LocationFor(zipCodes[1]));
        await lookup.WaitForCallsAsync(4);

        lookup.Complete(zipCodes[2], LocationFor(zipCodes[2]));
        lookup.Complete(zipCodes[3], LocationFor(zipCodes[3]));
        Location[] results = await Task.WhenAll(requests);

        Assert.AreEqual(2, lookup.MaxInFlight);
        Assert.AreEqual(4, lookup.Calls);
        for (int i = 0; i < zipCodes.Length; i++)
        {
            Assert.AreEqual(LocationFor(zipCodes[i]), results[i]);
        }
    }

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsyncQueuedZipRequestedTwiceStillOneLookup(CacheKind kind)
    {
        FakeZipLookup lookup = new();
        using IZipCache cache = CacheImplementations.Create(kind, lookup, maxConcurrentLookups: 1);

        Task<Location> first = cache.GetAsync("10001");
        Task<Location> queuedA = cache.GetAsync("10002");
        Task<Location> queuedB = cache.GetAsync("10002");
        Assert.AreEqual(1, lookup.Calls);

        lookup.Complete("10001", LocationFor("10001"));
        await lookup.WaitForCallsAsync(2);
        lookup.Complete("10002", LocationFor("10002"));

        await Task.WhenAll(first, queuedA, queuedB);
        Assert.AreSame(await queuedA, await queuedB);
        Assert.AreEqual(1, lookup.CallsFor("10002"));
        Assert.AreEqual(1, lookup.MaxInFlight);
    }

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsyncFailedLookupReleasesItsSlot(CacheKind kind)
    {
        FakeZipLookup lookup = new();
        using IZipCache cache = CacheImplementations.Create(kind, lookup, maxConcurrentLookups: 1);
        Task<Location> failing = cache.GetAsync("10001");
        Task<Location> queued = cache.GetAsync("10002");

        lookup.Fail("10001", new InvalidOperationException("Service unavailable"));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => failing);
        await lookup.WaitForCallsAsync(2);
        lookup.Complete("10002", LocationFor("10002"));

        Assert.AreEqual(LocationFor("10002"), await queued);
    }

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task DisposeWithLookupsRunningAndQueuedLetsThemFinish(CacheKind kind)
    {
        // The semaphore must outlive Dispose until the last lookup releases it; disposing it
        // early would make Release throw and leave the queued lookup waiting forever.
        FakeZipLookup lookup = new();
        IZipCache cache = CacheImplementations.Create(kind, lookup, maxConcurrentLookups: 1);
        Task<Location> running = cache.GetAsync("10001");
        Task<Location> queued = cache.GetAsync("10002");

        cache.Dispose();
        await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => cache.GetAsync("10003"));

        lookup.Complete("10001", LocationFor("10001"));
        await lookup.WaitForCallsAsync(2);
        lookup.Complete("10002", LocationFor("10002"));

        Assert.AreEqual(LocationFor("10001"), await running);
        Assert.AreEqual(LocationFor("10002"), await queued);
        cache.Dispose();
    }

    [TestMethod]
    [DynamicData(nameof(InvalidLimits))]
    public void ConstructorLimitNotPositiveThrowsArgumentOutOfRangeException(CacheKind kind, int maxConcurrentLookups)
    {
        ArgumentOutOfRangeException exception = Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => CacheImplementations.Create(kind, new FakeZipLookup(), maxConcurrentLookups));

        Assert.AreEqual("maxConcurrentLookups", exception.ParamName);
    }

    private static readonly int[] _InvalidLimits = [0, -1];

    public static IEnumerable<object[]> InvalidLimits =>
        from row in CacheImplementations.All
        from limit in _InvalidLimits
        select new object[] { row[0], limit };

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsyncAfterDisposeThrowsObjectDisposedException(CacheKind kind)
    {
        FakeZipLookup lookup = new();
        IZipCache cache = CacheImplementations.Create(kind, lookup);
        cache.Dispose();
        cache.Dispose(); // Repeated disposal is harmless.

        await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => cache.GetAsync("10001"));
        Assert.AreEqual(0, lookup.Calls);
    }
}
