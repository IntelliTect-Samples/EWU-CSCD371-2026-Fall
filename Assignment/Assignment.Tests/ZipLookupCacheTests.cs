using Assignment.Tests.Fakes;

namespace Assignment.Tests;

[TestClass]
public sealed class ZipLookupCacheTests
{
    private const string Cheney = "99004";
    private const string Spokane = "99201";
    private static readonly Location CheneyLocation = new("Cheney", "WA");
    private static readonly Location SpokaneLocation = new("Spokane", "WA");

    // ---- 1. Single lookup per ZIP code ----

    [TestMethod]
    public async Task GetAsync_ConcurrentRequestsForSameZip_CallsLookupExactlyOnce()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

        // Both requests start while the first lookup is still gated (in flight).
        Task<Location> first = cache.GetAsync(Cheney);
        Task<Location> second = cache.GetAsync(Cheney);

        // Assert before releasing the gate: a duplicate lookup would already have happened by now.
        Assert.AreEqual(1, lookup.CallCount(Cheney));

        lookup.Complete(Cheney, CheneyLocation);
        Location[] results = await Task.WhenAll(first, second);

        Assert.AreSame(CheneyLocation, results[0]);
        Assert.AreSame(CheneyLocation, results[1]);
    }

    [TestMethod]
    public async Task GetAsync_AfterLookupCompletes_ServesFromCacheWithoutLookup()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);
        Task<Location> first = cache.GetAsync(Cheney);
        lookup.Complete(Cheney, CheneyLocation);
        await first;

        Location cached = await cache.GetAsync(Cheney);

        Assert.AreSame(CheneyLocation, cached);
        Assert.AreEqual(1, lookup.CallCount(Cheney));
    }

    [TestMethod]
    public async Task GetAsync_DifferentZips_DoNotWaitOnEachOther()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

        Task<Location> cheney = cache.GetAsync(Cheney);
        Task<Location> spokane = cache.GetAsync(Spokane);
        lookup.Complete(Spokane, SpokaneLocation);

        Assert.AreSame(SpokaneLocation, await spokane);
        Assert.IsFalse(cheney.IsCompleted);
        Assert.AreEqual(1, lookup.CallCount(Cheney));
        Assert.AreEqual(1, lookup.CallCount(Spokane));
    }

    [TestMethod]
    public async Task GetAsync_DuringLookup_DoesNotHoldLock()
    {
        ZipLookupCache? cache = null;
        DelegateZipLookup lookup = new(zipCode =>
        {
            if (zipCode == Cheney)
            {
                // Another thread uses the cache while this lookup is running.
                // If the cache held its lock while calling IZipLookup, this would deadlock.
                Task<Location> other = Task.Run(() => cache!.GetAsync(Spokane));
                return other.ContinueWith(_ => CheneyLocation, TaskScheduler.Default);
            }
            return Task.FromResult(SpokaneLocation);
        });
        cache = new ZipLookupCache(lookup);

        Location result = await cache.GetAsync(Cheney);

        Assert.AreSame(CheneyLocation, result);
        Assert.AreEqual(2, lookup.Calls);
    }

    // ---- 3. Statistics ----

    [TestMethod]
    public async Task Statistics_CountInFlightAndCompletedEntriesAsHits()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

        Task<Location> miss = cache.GetAsync(Cheney);
        Task<Location> inFlightHit = cache.GetAsync(Cheney);
        lookup.Complete(Cheney, CheneyLocation);
        await Task.WhenAll(miss, inFlightHit);
        await cache.GetAsync(Cheney);

        Assert.AreEqual(1, cache.Misses);
        Assert.AreEqual(2, cache.Hits);
    }

    [TestMethod]
    public void Statistics_NewCache_AreZero()
    {
        ZipLookupCache cache = new(new GatedZipLookup());

        Assert.AreEqual(0, cache.Hits);
        Assert.AreEqual(0, cache.Misses);
    }

    // ---- 4. Exception handling ----

    [TestMethod]
    public async Task GetAsync_LookupFaults_AllWaitersObserveSameUnwrappedException()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);
        using CancellationTokenSource cancellation = new();
        InvalidOperationException error = new("Lookup failed.");

        Task<Location> first = cache.GetAsync(Cheney);
        Task<Location> second = cache.GetAsync(Cheney);
        Task<Location> withToken = cache.GetAsync(Cheney, cancellation.Token);
        lookup.Fail(Cheney, error);

        Assert.AreSame(error, await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => first));
        Assert.AreSame(error, await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => second));
        Assert.AreSame(error, await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => withToken));
        Assert.AreEqual(1, lookup.CallCount(Cheney));
    }

    [TestMethod]
    public async Task GetAsync_AfterLookupFaults_RetriesLookup()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);
        Task<Location> failed = cache.GetAsync(Cheney);
        lookup.Fail(Cheney, new InvalidOperationException("Lookup failed."));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => failed);

        Task<Location> retry = cache.GetAsync(Cheney);
        lookup.Complete(Cheney, CheneyLocation);

        Assert.AreSame(CheneyLocation, await retry);
        Assert.AreEqual(2, lookup.CallCount(Cheney));
        Assert.AreEqual(2, cache.Misses);
        Assert.AreEqual(0, cache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_LookupThrowsSynchronously_ThrowsSameExceptionAndIsNotCached()
    {
        InvalidOperationException error = new("Lookup threw before returning a task.");
        DelegateZipLookup lookup = new(_ => throw error);
        ZipLookupCache cache = new(lookup);

        InvalidOperationException first = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => cache.GetAsync(Cheney));
        InvalidOperationException second = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => cache.GetAsync(Cheney));

        Assert.AreSame(error, first);
        Assert.AreSame(error, second);
        Assert.AreEqual(2, lookup.Calls);
    }

    [TestMethod]
    public void Constructor_NullLookup_ThrowsArgumentNullException()
    {
        ArgumentNullException exception = Assert.ThrowsExactly<ArgumentNullException>(() => new ZipLookupCache(null!));

        Assert.AreEqual("lookup", exception.ParamName);
    }

    [TestMethod]
    public void GetAsync_NullZipCode_ThrowsArgumentNullException()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

        ArgumentNullException exception = Assert.ThrowsExactly<ArgumentNullException>(() => cache.GetAsync(null!));

        Assert.AreEqual("zipCode", exception.ParamName);
        Assert.AreEqual(0, lookup.TotalCalls);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    public void GetAsync_EmptyOrWhiteSpaceZipCode_ThrowsArgumentException(string zipCode)
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

        ArgumentException exception = Assert.ThrowsExactly<ArgumentException>(() => cache.GetAsync(zipCode));

        Assert.AreEqual("zipCode", exception.ParamName);
        Assert.AreEqual(0, lookup.TotalCalls);
    }

    // ---- 5. Cancellation ----

    [TestMethod]
    public async Task GetAsync_OneCallerCancels_OtherCallersStillGetResult()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);
        using CancellationTokenSource cancellation = new();

        Task<Location> canceled = cache.GetAsync(Cheney, cancellation.Token);
        Task<Location> other = cache.GetAsync(Cheney);
        await cancellation.CancelAsync();

        // The canceled caller stops waiting while the lookup is still gated.
        await Assert.ThrowsAsync<OperationCanceledException>(() => canceled);
        Assert.IsFalse(other.IsCompleted);

        lookup.Complete(Cheney, CheneyLocation);

        Assert.AreSame(CheneyLocation, await other);
        // The shared lookup kept running and its result was cached.
        Assert.AreSame(CheneyLocation, await cache.GetAsync(Cheney));
        Assert.AreEqual(1, lookup.CallCount(Cheney));
    }

    [TestMethod]
    public async Task GetAsync_LookupIsCanceled_IsNotCached()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);
        Task<Location> first = cache.GetAsync(Cheney);
        lookup.Cancel(Cheney);
        await Assert.ThrowsAsync<OperationCanceledException>(() => first);

        Task<Location> retry = cache.GetAsync(Cheney);
        lookup.Complete(Cheney, CheneyLocation);

        Assert.AreSame(CheneyLocation, await retry);
        Assert.AreEqual(2, lookup.CallCount(Cheney));
    }

    [TestMethod]
    public async Task GetAsync_AlreadyCanceledToken_DoesNotStartLookup()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);
        using CancellationTokenSource cancellation = new();
        await cancellation.CancelAsync();

        Task<Location> request = cache.GetAsync(Cheney, cancellation.Token);

        Assert.IsTrue(request.IsCanceled);
        Assert.AreEqual(0, lookup.TotalCalls);
        Assert.AreEqual(0, cache.Misses);
        Assert.AreEqual(0, cache.Hits);
    }

    // ---- 6. Stress ----

    [TestMethod]
    public async Task GetAsync_ThousandsOfConcurrentRequests_OneLookupPerZip()
    {
        const int requestCount = 2_000;
        string[] zipCodes = [.. Enumerable.Range(0, 10).Select(i => $"9900{i}")];
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);
        Task<Location>[] requests = new Task<Location>[requestCount];

        // Start every request from thread-pool threads while all lookups are still gated.
        Task[] starters = [.. Enumerable.Range(0, requestCount).Select(i =>
            Task.Run(() => { requests[i] = cache.GetAsync(zipCodes[i % zipCodes.Length]); }))];
        await Task.WhenAll(starters);

        foreach (string zipCode in zipCodes)
        {
            lookup.Complete(zipCode, new Location(zipCode, "WA"));
        }
        Location[] results = await Task.WhenAll(requests);

        foreach (string zipCode in zipCodes)
        {
            Assert.AreEqual(1, lookup.CallCount(zipCode), zipCode);
        }
        for (int i = 0; i < requestCount; i++)
        {
            Assert.AreEqual(zipCodes[i % zipCodes.Length], results[i].City);
        }
        Assert.AreEqual(zipCodes.Length, lookup.TotalCalls);
        Assert.AreEqual(zipCodes.Length, cache.Misses);
        Assert.AreEqual(requestCount - zipCodes.Length, cache.Hits);
        Assert.AreEqual(requestCount, cache.Hits + cache.Misses);
    }
}
