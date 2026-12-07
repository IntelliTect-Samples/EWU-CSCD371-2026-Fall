namespace Assignment.Tests;

[TestClass]
public class ZipLookupCacheTests
{
    [TestMethod]
    public async Task GetAsync_SameZipConcurrently_PerformsSingleLookup()
    {
        GatedZipLookup lookup = new();
        await using ZipLookupCache cache = new(lookup);

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("99201");

        Assert.AreEqual(1, lookup.CallCount);

        Location expected = new("Spokane", "WA");
        lookup.Complete(expected);

        Assert.AreEqual(expected, await first);
        Assert.AreEqual(expected, await second);
    }

    [TestMethod]
    public async Task GetAsync_ConcurrentRequests_RecordsHitsAndMisses()
    {
        GatedZipLookup lookup = new();
        await using ZipLookupCache cache = new(lookup);

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("99201");

        Assert.AreEqual(1, cache.Misses);
        Assert.AreEqual(1, cache.Hits);
        Assert.AreEqual(1, lookup.CallCount);

        lookup.Complete(new Location("Spokane", "WA"));

        await Task.WhenAll(first, second);
    }

    [TestMethod]
    public async Task GetAsync_CompletedLookup_ReturnsCachedResult()
    {
        GatedZipLookup lookup = new();
        await using ZipLookupCache cache = new(lookup);
        Location expected = new("Spokane", "WA");

        Task<Location> first = cache.GetAsync("99201");
        lookup.Complete(expected);

        Assert.AreEqual(expected, await first);
        Assert.AreEqual(expected, await cache.GetAsync("99201"));

        Assert.AreEqual(1, lookup.CallCount);
        Assert.AreEqual(1, cache.Misses);
        Assert.AreEqual(1, cache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_DifferentZipCodes_DoNotBlockEachOther()
    {
        IndependentZipLookup lookup = new();
        await using ZipLookupCache cache = new(lookup);

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("99206");

        Assert.AreEqual(2, lookup.CallCount);
        Assert.IsFalse(first.IsCompleted);

        Location valley = new("Spokane Valley", "WA");
        lookup.Complete("99206", valley);

        Assert.AreEqual(valley, await second);
        Assert.IsFalse(first.IsCompleted);

        Location spokane = new("Spokane", "WA");
        lookup.Complete("99201", spokane);

        Assert.AreEqual(spokane, await first);
        Assert.AreEqual(2, cache.Misses);
        Assert.AreEqual(0, cache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_FailedLookup_SharesExceptionAndAllowsRetry()
    {
        RetryZipLookup lookup = new();
        await using ZipLookupCache cache = new(lookup);

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("99201");

        InvalidOperationException expected = new("Lookup failed");

        lookup.Completion.SetException(expected);

        InvalidOperationException firstError =
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                async () => await first);

        InvalidOperationException secondError =
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                async () => await second);

        Assert.AreSame(expected, firstError);
        Assert.AreSame(expected, secondError);
        Assert.AreEqual(1, lookup.CallCount);

        lookup.Reset();

        Task<Location> retry = cache.GetAsync("99201");
        Location location = new("Spokane", "WA");

        lookup.Completion.SetResult(location);

        Assert.AreEqual(location, await retry);
        Assert.AreEqual(2, lookup.CallCount);
        Assert.AreEqual(2, cache.Misses);
        Assert.AreEqual(1, cache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_SynchronousException_AllowsRetry()
    {
        SynchronousZipLookup lookup = new();
        await using ZipLookupCache cache = new(lookup);

        InvalidOperationException error =
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                async () => await cache.GetAsync("99201"));

        Assert.AreSame(lookup.Error, error);

        Location result = await cache.GetAsync("99201");

        Assert.AreEqual(new Location("Spokane", "WA"), result);
        Assert.AreEqual(2, lookup.CallCount);
        Assert.AreEqual(2, cache.Misses);
        Assert.AreEqual(0, cache.Hits);
    }

    [TestMethod]
    public void Constructor_NullLookup_ThrowsArgumentNullException()
    {
        ArgumentNullException error =
            Assert.ThrowsExactly<ArgumentNullException>(
                () => new ZipLookupCache(null!));

        Assert.AreEqual("lookup", error.ParamName);
    }

    [TestMethod]
    public async Task GetAsync_NullZipCode_ThrowsArgumentNullException()
    {
        await using ZipLookupCache cache = new(new GatedZipLookup());

        ArgumentNullException error =
            await Assert.ThrowsExactlyAsync<ArgumentNullException>(
                async () => await cache.GetAsync(null!));

        Assert.AreEqual("zipCode", error.ParamName);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    public async Task GetAsync_InvalidZipCode_ThrowsArgumentException(
        string zipCode)
    {
        await using ZipLookupCache cache = new(new GatedZipLookup());

        ArgumentException error =
            await Assert.ThrowsExactlyAsync<ArgumentException>(
                async () => await cache.GetAsync(zipCode));

        Assert.AreEqual("zipCode", error.ParamName);
    }

    [TestMethod]
    public async Task GetAsync_CallerCancellation_DoesNotCancelSharedLookup()
    {
        GatedZipLookup lookup = new();
        await using ZipLookupCache cache = new(lookup);

        using CancellationTokenSource cancellation = new();

        Task<Location> first = cache.GetAsync("99201", cancellation.Token);
        Task<Location> second = cache.GetAsync("99201");

        cancellation.Cancel();

        await Assert.ThrowsExactlyAsync<TaskCanceledException>(
            async () => await first);

        Assert.IsFalse(second.IsCompleted);

        Location expected = new("Spokane", "WA");
        lookup.Complete(expected);

        Assert.AreEqual(expected, await second);
        Assert.AreEqual(expected, await cache.GetAsync("99201"));
        Assert.AreEqual(1, lookup.CallCount);
        Assert.AreEqual(1, cache.Misses);
        Assert.AreEqual(2, cache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_CanceledLookup_AllowsRetry()
    {
        RetryZipLookup lookup = new();
        await using ZipLookupCache cache = new(lookup);

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("99201");

        lookup.Completion.SetCanceled();

        await Assert.ThrowsExactlyAsync<TaskCanceledException>(
            async () => await first);

        await Assert.ThrowsExactlyAsync<TaskCanceledException>(
            async () => await second);

        lookup.Reset();

        Task<Location> retry = cache.GetAsync("99201");
        Location expected = new("Spokane", "WA");

        lookup.Completion.SetResult(expected);

        Assert.AreEqual(expected, await retry);
        Assert.AreEqual(2, lookup.CallCount);
        Assert.AreEqual(2, cache.Misses);
        Assert.AreEqual(1, cache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_AlreadyCanceledToken_DoesNotStartLookup()
    {
        GatedZipLookup lookup = new();
        await using ZipLookupCache cache = new(lookup);

        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            async () => await cache.GetAsync("99201", cancellation.Token));

        Assert.AreEqual(0, lookup.CallCount);
        Assert.AreEqual(0, cache.Misses);
        Assert.AreEqual(0, cache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_1000ConcurrentRequests_PerformsOneLookupPerZip()
    {
        const int requestCount = 1000;
        const int zipCodeCount = 10;

        GatedStressZipLookup lookup =
            new(zipCodeCount);
        await using ZipLookupCache cache = new(lookup);

        TaskCompletionSource<bool> allRequestsReady =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> startRequests =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        int readyCount = 0;

        Task<Location>[] requests = Enumerable
            .Range(0, requestCount)
            .Select(index => Task.Run(async () =>
            {
                if (Interlocked.Increment(ref readyCount) == requestCount)
                {
                    allRequestsReady.SetResult(true);
                }

                await startRequests.Task;

                string zipCode = $"9920{index % zipCodeCount}";
                return await cache.GetAsync(zipCode);
            }))
            .ToArray();

        await allRequestsReady.Task;
        startRequests.SetResult(true);
        await lookup.AllLookupsStarted.Task;

        lookup.CompleteAll();

        Location[] results = await Task.WhenAll(requests);

        Assert.AreEqual(requestCount, results.Length);
        Assert.AreEqual(zipCodeCount, lookup.CallCount);
        Assert.AreEqual(zipCodeCount, cache.Misses);
        Assert.AreEqual(requestCount - zipCodeCount, cache.Hits);
        Assert.AreEqual(requestCount, cache.Misses + cache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_ConcurrencyLimit_RestrictsActiveLookups()
    {
        IndependentZipLookup lookup = new();
        await using ZipLookupCache cache = new(
            lookup, maxConcurrentLookups: 2);

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("99206");
        Task<Location> third = cache.GetAsync("99207");

        try
        {
            Assert.AreEqual(2, lookup.CallCount);
            Assert.IsFalse(third.IsCompleted);
        }
        finally
        {
            lookup.Complete("99201", new Location("Spokane", "WA"));
            lookup.Complete("99206", new Location("Spokane Valley", "WA"));

            await lookup.ThirdLookupStarted.Task.WaitAsync(
                TimeSpan.FromSeconds(5));
            lookup.Complete("99207", new Location("Spokane", "WA"));
        }

        await Task.WhenAll(first, second, third);

        Assert.AreEqual(3, lookup.CallCount);
        Assert.AreEqual(3, cache.Misses);
        Assert.AreEqual(0, cache.Hits);

    }

    [TestMethod]
    public async Task DisposeAsync_WaitsForActiveLookup()
    {
        GatedZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);

        Task<Location> request = cache.GetAsync("99201");
        Task disposal = cache.DisposeAsync().AsTask();

        try
        {
            Assert.IsFalse(disposal.IsCompleted);
        }
        finally
        {
            lookup.Complete(new Location("Spokane", "WA"));
            await disposal;
        }

        Assert.AreEqual(new Location("Spokane", "WA"), await request);

        await Assert.ThrowsExactlyAsync<ObjectDisposedException>(
            async () => await cache.GetAsync("99206"));
    }

    private sealed class GatedZipLookup : IZipLookup
    {
        private readonly TaskCompletionSource<Location> _Completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int CallCount { get; private set; }

        public Task<Location> LookupAsync(
            string zipCode,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return _Completion.Task;
        }

        public void Complete(Location location)
        {
            _Completion.SetResult(location);
        }
    }

    private sealed class GatedStressZipLookup : IZipLookup
    {
        private readonly Lock _Lock = new();
        private readonly Dictionary<string,
            TaskCompletionSource<Location>> _Completions = [];
        private readonly int _ExpectedLookupCount;
        private int _CallCount;

        public GatedStressZipLookup(int expectedLookupCount)
        {
            _ExpectedLookupCount = expectedLookupCount;
            AllLookupsStarted = new(
                TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public TaskCompletionSource<bool> AllLookupsStarted { get; }

        public int CallCount => Volatile.Read(ref _CallCount);

        public Task<Location> LookupAsync(
            string zipCode,
            CancellationToken cancellationToken = default)
        {
            lock (_Lock)
            {
                if (!_Completions.TryGetValue(
                    zipCode,
                    out TaskCompletionSource<Location>? completion))
                {
                    completion = new(
                        TaskCreationOptions.RunContinuationsAsynchronously);
                    _Completions.Add(zipCode, completion);

                    int callCount =
                        Interlocked.Increment(ref _CallCount);

                    if (callCount == _ExpectedLookupCount)
                    {
                        AllLookupsStarted.SetResult(true);
                    }
                }

                return completion.Task;
            }
        }

        public void CompleteAll()
        {
            lock (_Lock)
            {
                foreach ((string zipCode,
                    TaskCompletionSource<Location> completion)
                    in _Completions)
                {
                    completion.TrySetResult(
                        new Location($"City-{zipCode}", "WA"));
                }
            }
        }
    }

    private sealed class IndependentZipLookup : IZipLookup
    {
        private readonly Dictionary<string,
            TaskCompletionSource<Location>> _Completions = [];

        public int CallCount { get; private set; }

        public TaskCompletionSource<bool> ThirdLookupStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<Location> LookupAsync(
            string zipCode,
            CancellationToken cancellationToken = default)
        {
            CallCount++;

            TaskCompletionSource<Location> completion = new(
                TaskCreationOptions.RunContinuationsAsynchronously);

            _Completions.Add(zipCode, completion);

            if (CallCount == 3)
            {
                ThirdLookupStarted.TrySetResult(true);
            }

            return completion.Task;
        }

        public void Complete(string zipCode, Location location)
        {
            _Completions[zipCode].SetResult(location);
        }
    }

    private sealed class RetryZipLookup : IZipLookup
    {
        public int CallCount { get; private set; }

        public TaskCompletionSource<Location> Completion { get; private set; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<Location> LookupAsync(
            string zipCode,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Completion.Task;
        }

        public void Reset()
        {
            Completion = new(
                TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    private sealed class SynchronousZipLookup : IZipLookup
    {
        public int CallCount { get; private set; }

        public InvalidOperationException Error { get; } =
            new("Lookup failed synchronously");

        public Task<Location> LookupAsync(
            string zipCode,
            CancellationToken cancellationToken = default)
        {
            CallCount++;

            if (CallCount == 1)
            {
                throw Error;
            }

            return Task.FromResult(new Location("Spokane", "WA"));
        }
    }
}
