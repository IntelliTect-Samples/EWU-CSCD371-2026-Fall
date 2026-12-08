namespace Assignment.Tests;

/// <summary>
/// Requirement tests, run against every thread-safe implementation. Each test controls when
/// lookups finish through <see cref="FakeZipLookup"/> and asserts only on outcomes.
/// </summary>
[TestClass]
public sealed class ZipCacheTests
{
    private const string Spokane = "99201";
    private const string Cheney = "99004";
    private static readonly Location _SpokaneLocation = new("Spokane", "WA");
    private static readonly Location _CheneyLocation = new("Cheney", "WA");

    // ----- 2. Thread safety -------------------------------------------------------------

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsyncSameZipConcurrentlyCallsLookupOnceAndSharesResult(CacheKind kind)
    {
        FakeZipLookup lookup = new();
        IZipCache cache = CacheImplementations.Create(kind, lookup);

        Task<Location>[] requests = [.. Enumerable.Range(0, 5).Select(_ => cache.GetAsync(Spokane))];

        Assert.AreEqual(1, lookup.Calls);
        Assert.IsFalse(requests.Any(request => request.IsCompleted));

        lookup.Complete(Spokane, _SpokaneLocation);
        Location[] results = await Task.WhenAll(requests);

        Assert.IsTrue(results.All(result => ReferenceEquals(result, _SpokaneLocation)));
        Assert.AreEqual(1, lookup.Calls);
    }

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsyncCompletedEntryIsServedWithoutAnotherLookup(CacheKind kind)
    {
        FakeZipLookup lookup = new();
        IZipCache cache = CacheImplementations.Create(kind, lookup);
        Task<Location> first = cache.GetAsync(Spokane);
        lookup.Complete(Spokane, _SpokaneLocation);
        await first;

        Location second = await cache.GetAsync(Spokane);

        Assert.AreSame(_SpokaneLocation, second);
        Assert.AreEqual(1, lookup.Calls);
    }

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsyncDifferentZipsDoNotWaitOnEachOther(CacheKind kind)
    {
        FakeZipLookup lookup = new();
        IZipCache cache = CacheImplementations.Create(kind, lookup);

        Task<Location> spokane = cache.GetAsync(Spokane);
        Task<Location> cheney = cache.GetAsync(Cheney);

        // Spokane's lookup is still blocked, yet Cheney's lookup started and can finish.
        Assert.AreEqual(1, lookup.CallsFor(Cheney));
        lookup.Complete(Cheney, _CheneyLocation);

        Assert.AreSame(_CheneyLocation, await cheney);
        Assert.IsFalse(spokane.IsCompleted);

        lookup.Complete(Spokane, _SpokaneLocation);
        Assert.AreSame(_SpokaneLocation, await spokane);
    }

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsyncWhileLookupRunsCacheIsUsableFromAnotherThread(CacheKind kind)
    {
        // If the cache held its lock while calling IZipLookup, the request made from another
        // thread inside the lookup would block forever and the test would hit its timeout.
        FakeZipLookup lookup = new();
        IZipCache cache = CacheImplementations.Create(kind, lookup);
        Task<Location>? cheney = null;
        lookup.OnLookup = zipCode =>
        {
            if (zipCode == Spokane)
            {
                Task.Run(() => { cheney = cache.GetAsync(Cheney); }).GetAwaiter().GetResult();
            }
        };

        Task<Location> spokane = cache.GetAsync(Spokane);

        Assert.IsNotNull(cheney);
        Task<Location> cheneyRequest = cheney;
        lookup.Complete(Spokane, _SpokaneLocation);
        lookup.Complete(Cheney, _CheneyLocation);
        Assert.AreSame(_SpokaneLocation, await spokane);
        Assert.AreSame(_CheneyLocation, await cheneyRequest);
    }

    // ----- 3. Statistics ----------------------------------------------------------------

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task StatisticsCountMissesAndInFlightAndCompletedHits(CacheKind kind)
    {
        FakeZipLookup lookup = new();
        IZipCache cache = CacheImplementations.Create(kind, lookup);

        Task<Location> first = cache.GetAsync(Spokane);
        Assert.AreEqual(1L, cache.Misses);
        Assert.AreEqual(0L, cache.Hits);

        Task<Location> inFlightHit = cache.GetAsync(Spokane);
        Assert.AreEqual(1L, cache.Misses);
        Assert.AreEqual(1L, cache.Hits);

        lookup.Complete(Spokane, _SpokaneLocation);
        await Task.WhenAll(first, inFlightHit);
        await cache.GetAsync(Spokane);
        Task<Location> otherZip = cache.GetAsync(Cheney);

        Assert.AreEqual(2L, cache.Misses);
        Assert.AreEqual(2L, cache.Hits);

        lookup.Complete(Cheney, _CheneyLocation);
        await otherZip;
    }

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task StatisticsRetryAfterFailureCountsAsAnotherMiss(CacheKind kind)
    {
        FakeZipLookup lookup = new();
        IZipCache cache = CacheImplementations.Create(kind, lookup);
        Task<Location> failed = cache.GetAsync(Spokane);
        lookup.Fail(Spokane, new InvalidOperationException("Service unavailable"));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => failed);

        Task<Location> retry = cache.GetAsync(Spokane);
        lookup.Complete(Spokane, _SpokaneLocation);
        await retry;

        Assert.AreEqual(2L, cache.Misses);
        Assert.AreEqual(0L, cache.Hits);
    }

    // ----- 4. Exception handling --------------------------------------------------------

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsyncLookupReturnsFaultedTaskEveryWaiterGetsSameUnwrappedException(CacheKind kind)
    {
        FakeZipLookup lookup = new();
        IZipCache cache = CacheImplementations.Create(kind, lookup);
        InvalidOperationException expected = new("Service unavailable");

        Task<Location> first = cache.GetAsync(Spokane);
        Task<Location> second = cache.GetAsync(Spokane);
        lookup.Fail(Spokane, expected);

        InvalidOperationException firstException = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => first);
        InvalidOperationException secondException = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => second);
        Assert.AreSame(expected, firstException);
        Assert.AreSame(expected, secondException);
    }

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsyncLookupThrowsBeforeReturningTaskCallerGetsSameExceptionAndNothingHangs(CacheKind kind)
    {
        InvalidOperationException expected = new("Thrown synchronously");
        FakeZipLookup lookup = new() { ThrowSynchronously = expected };
        IZipCache cache = CacheImplementations.Create(kind, lookup);

        Task<Location> request = cache.GetAsync(Spokane);

        InvalidOperationException actual = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => request);
        Assert.AreSame(expected, actual);
    }

    [TestMethod]
    public async Task GetAsyncWaitersOnLookupThatThrowsSynchronouslyAllGetSameException()
    {
        // ZipLookupCache publishes its entry before calling IZipLookup, so a second caller can
        // join while the lookup is still being called. Here it joins from another thread inside
        // the lookup, which then throws before returning a task. (LazyZipLookupCache has no such
        // window: a same-ZIP caller waits inside Lazy.Value until the faulted task exists.)
        InvalidOperationException expected = new("Thrown synchronously");
        FakeZipLookup lookup = new() { ThrowSynchronously = expected };
        ZipLookupCache cache = new(lookup);
        Task<Location>? joined = null;
        lookup.OnLookup = _ =>
        {
            if (joined is null)
            {
                Task.Run(() => { joined = cache.GetAsync(Spokane); }).GetAwaiter().GetResult();
            }
        };

        Task<Location> first = cache.GetAsync(Spokane);

        Assert.IsNotNull(joined);
        Task<Location> joinedRequest = joined;
        Assert.AreEqual(1, lookup.Calls);
        Assert.AreSame(expected, await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => first));
        Assert.AreSame(expected, await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => joinedRequest));
    }

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsyncAfterFaultedLookupTriesAgain(CacheKind kind)
    {
        FakeZipLookup lookup = new();
        IZipCache cache = CacheImplementations.Create(kind, lookup);
        Task<Location> failed = cache.GetAsync(Spokane);
        lookup.Fail(Spokane, new InvalidOperationException("Service unavailable"));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => failed);

        Task<Location> retry = cache.GetAsync(Spokane);
        lookup.Complete(Spokane, _SpokaneLocation);

        Assert.AreSame(_SpokaneLocation, await retry);
        Assert.AreEqual(2, lookup.Calls);
    }

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsyncAfterSynchronousThrowTriesAgain(CacheKind kind)
    {
        FakeZipLookup lookup = new() { ThrowSynchronously = new InvalidOperationException("Thrown synchronously") };
        IZipCache cache = CacheImplementations.Create(kind, lookup);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => cache.GetAsync(Spokane));

        lookup.ThrowSynchronously = null;
        Task<Location> retry = cache.GetAsync(Spokane);
        lookup.Complete(Spokane, _SpokaneLocation);

        Assert.AreSame(_SpokaneLocation, await retry);
        Assert.AreEqual(2, lookup.Calls);
    }

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public void ConstructorNullLookupThrowsArgumentNullException(CacheKind kind)
    {
        ArgumentNullException exception = Assert.ThrowsExactly<ArgumentNullException>(
            () => CacheImplementations.Create(kind, null!));

        Assert.AreEqual("lookup", exception.ParamName);
    }

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsyncNullZipCodeThrowsArgumentNullException(CacheKind kind)
    {
        FakeZipLookup lookup = new();
        IZipCache cache = CacheImplementations.Create(kind, lookup);

        ArgumentNullException exception = await Assert.ThrowsExactlyAsync<ArgumentNullException>(() => cache.GetAsync(null!));

        Assert.AreEqual("zipCode", exception.ParamName);
        Assert.AreEqual(0, lookup.Calls);
    }

    [TestMethod]
    [DynamicData(nameof(EmptyZipCodes))]
    public async Task GetAsyncEmptyOrWhiteSpaceZipCodeThrowsArgumentException(CacheKind kind, string zipCode)
    {
        FakeZipLookup lookup = new();
        IZipCache cache = CacheImplementations.Create(kind, lookup);

        ArgumentException exception = await Assert.ThrowsExactlyAsync<ArgumentException>(() => cache.GetAsync(zipCode));

        Assert.AreEqual("zipCode", exception.ParamName);
        Assert.AreEqual(0, lookup.Calls);
    }

    private static readonly string[] _EmptyZipCodes = ["", " ", "\t"];

    public static IEnumerable<object[]> EmptyZipCodes =>
        from row in CacheImplementations.All
        from zipCode in _EmptyZipCodes
        select new object[] { row[0], zipCode };

    // ----- 5. Cancellation --------------------------------------------------------------

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsyncOneCallerCancelsOthersStillGetResultAndLookupKeepsRunning(CacheKind kind)
    {
        FakeZipLookup lookup = new();
        IZipCache cache = CacheImplementations.Create(kind, lookup);
        using CancellationTokenSource cancellation = new();

        Task<Location> canceled = cache.GetAsync(Spokane, cancellation.Token);
        Task<Location> patient = cache.GetAsync(Spokane);
        await cancellation.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => canceled);
        Assert.IsFalse(patient.IsCompleted);

        lookup.Complete(Spokane, _SpokaneLocation);

        Assert.AreSame(_SpokaneLocation, await patient);
        Assert.AreEqual(1, lookup.Calls);
    }

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsyncCallerTokenIsNotPassedToSharedLookup(CacheKind kind)
    {
        FakeZipLookup lookup = new();
        IZipCache cache = CacheImplementations.Create(kind, lookup);
        using CancellationTokenSource cancellation = new();

        Task<Location> request = cache.GetAsync(Spokane, cancellation.Token);
        await cancellation.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => request);

        Assert.IsTrue(lookup.TokensReceived.All(token => !token.IsCancellationRequested));
        Assert.IsTrue(lookup.TokensReceived.All(token => token != cancellation.Token));
        lookup.Complete(Spokane, _SpokaneLocation);
    }

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsyncOnlyCallerCanceledLookupStillCompletesAndIsCached(CacheKind kind)
    {
        FakeZipLookup lookup = new();
        IZipCache cache = CacheImplementations.Create(kind, lookup);
        using CancellationTokenSource cancellation = new();
        Task<Location> canceled = cache.GetAsync(Spokane, cancellation.Token);
        await cancellation.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => canceled);

        lookup.Complete(Spokane, _SpokaneLocation);

        Assert.AreSame(_SpokaneLocation, await cache.GetAsync(Spokane));
        Assert.AreEqual(1, lookup.Calls);
    }

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsyncLookupCanceledAllWaitersSeeCancellationAndItIsNotCached(CacheKind kind)
    {
        FakeZipLookup lookup = new();
        IZipCache cache = CacheImplementations.Create(kind, lookup);
        Task<Location> first = cache.GetAsync(Spokane);
        Task<Location> second = cache.GetAsync(Spokane);

        lookup.Cancel(Spokane);

        await Assert.ThrowsAsync<OperationCanceledException>(() => first);
        await Assert.ThrowsAsync<OperationCanceledException>(() => second);

        Task<Location> retry = cache.GetAsync(Spokane);
        lookup.Complete(Spokane, _SpokaneLocation);
        Assert.AreSame(_SpokaneLocation, await retry);
        Assert.AreEqual(2, lookup.Calls);
    }

    [TestMethod]
    [DynamicData(nameof(CacheImplementations.All), typeof(CacheImplementations))]
    public async Task GetAsyncAlreadyCanceledTokenDoesNotStartLookup(CacheKind kind)
    {
        FakeZipLookup lookup = new();
        IZipCache cache = CacheImplementations.Create(kind, lookup);
        using CancellationTokenSource cancellation = new();
        await cancellation.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => cache.GetAsync(Spokane, cancellation.Token));

        Assert.AreEqual(0, lookup.Calls);
        Assert.AreEqual(0L, cache.Misses);
        Assert.AreEqual(0L, cache.Hits);
    }
}
