namespace Assignment.Tests;

[TestClass]
public class ZipLookupCacheTests
{
    private const string NorthPoleZip = "99705";
    private const string SmokeyBearZip = "20252";
    
    private readonly Location _northPole = new(City: "North Pole", State: "AK");
    private readonly Location _smokeyBear = new(City: "Washington", State: "DC");
    
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void Constructor_NullLookup_ThrowsArgumentNullException()
    {
        ArgumentNullException exception = 
            Assert.ThrowsExactly<ArgumentNullException>(() => 
                new ZipLookupCache(null!));
        
        Assert.AreEqual("lookup", exception.ParamName);
    }
    
    [TestMethod]
    public async Task GetAsync_NullZipCode_ThrowsArgumentNullException()
    {
        FakeZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);
        
        ArgumentNullException exception = 
            await Assert.ThrowsExactlyAsync<ArgumentNullException>(() => 
                cache.GetAsync(null!, TestContext.CancellationToken));
        
        Assert.AreEqual("zipCode", exception.ParamName);
    }
    
    [TestMethod]
    [DataRow("")]
    [DataRow(" ")]
    public async Task GetAsync_EmptyOrWhitespaceZipCode_ThrowsArgumentException(string zipCode)
    {
        FakeZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);
        
        ArgumentException exception = 
            await Assert.ThrowsExactlyAsync<ArgumentException>(() => 
                cache.GetAsync(zipCode, TestContext.CancellationToken));
        
        Assert.AreEqual("zipCode", exception.ParamName);
    }

    [TestMethod]
    public async Task GetAsync_SameZipCodeRequestedBeforeCompletion_ReturnsOneLookupResultToBoth()
    {
        TaskCompletionSource<Location> completion = NewCompletionSource();
        FakeZipLookup lookup = new();
        lookup.Add(NorthPoleZip, completion.Task);
        ZipLookupCache cache = new(lookup);
        
        Task<Location> firstRequest = cache.GetAsync(NorthPoleZip, TestContext.CancellationToken);
        Task<Location> secondRequest = cache.GetAsync(NorthPoleZip, TestContext.CancellationToken);
        
        completion.SetResult(_northPole);
        Location firstResult = await firstRequest;
        Location secondResult = await secondRequest;
        
        Assert.AreEqual(1, lookup.CallCount(NorthPoleZip));
        Assert.AreEqual(_northPole, firstResult);
        Assert.AreEqual(_northPole, secondResult);
    }
    
    [TestMethod]
    public async Task GetAsync_DifferentZipsRequestedBeforeCompletion_CompletesIndependently()
    {
        TaskCompletionSource<Location> northPoleCompletionSource = NewCompletionSource();
        TaskCompletionSource<Location> smokeyBearCompletionSource = NewCompletionSource();
        FakeZipLookup lookup = new();
        lookup.Add(NorthPoleZip, northPoleCompletionSource.Task);
        lookup.Add(SmokeyBearZip, smokeyBearCompletionSource.Task);
        ZipLookupCache cache = new(lookup);
        
        Task<Location> northPoleRequest = cache.GetAsync(NorthPoleZip, TestContext.CancellationToken);
        Task<Location> smokeyBearRequest = cache.GetAsync(SmokeyBearZip, TestContext.CancellationToken);
        
        smokeyBearCompletionSource.SetResult(_smokeyBear);
        Location smokeyBearResult = await smokeyBearRequest.WaitAsync(TestContext.CancellationToken);
        
        Assert.AreEqual(_smokeyBear, smokeyBearResult);
        Assert.IsFalse(northPoleCompletionSource.Task.IsCompleted);
        
        northPoleCompletionSource.SetResult(_northPole);
        Location northPoleResult = await northPoleRequest.WaitAsync(TestContext.CancellationToken);
        
        Assert.AreEqual(_northPole, northPoleResult);
        Assert.AreEqual(1, lookup.CallCount(NorthPoleZip));
        Assert.AreEqual(1, lookup.CallCount(SmokeyBearZip));
    }

    [TestMethod]
    public async Task GetAsync_SameZipBeforeAndAfterCompletion_RecordsOneMissAndTwoHits()
    {
        TaskCompletionSource<Location> completion = NewCompletionSource();
        FakeZipLookup lookup = new();
        lookup.Add(NorthPoleZip, completion.Task);
        ZipLookupCache cache = new(lookup);
        
        Assert.AreEqual(0, cache.Misses);
        Assert.AreEqual(0, cache.Hits);
        
        Task<Location> firstRequest = cache.GetAsync(NorthPoleZip, TestContext.CancellationToken);
        Task<Location> secondRequest = cache.GetAsync(NorthPoleZip, TestContext.CancellationToken);
        
        completion.SetResult(_northPole);
        await firstRequest;
        await secondRequest;
        
        Location cacheResult = await cache.GetAsync(NorthPoleZip, TestContext.CancellationToken);
        
        Assert.AreEqual(_northPole, cacheResult);
        Assert.AreEqual(1, lookup.CallCount(NorthPoleZip));
        Assert.AreEqual(1, cache.Misses);
        Assert.AreEqual(2, cache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_FaultedLookup_ReturnsSameExceptionToWaitersAndRetries()
    {
        TaskCompletionSource<Location> firstCompletion = NewCompletionSource();
        TaskCompletionSource<Location> retryCompletion = NewCompletionSource();
        FakeZipLookup lookup = new();
        lookup.Add(NorthPoleZip, firstCompletion.Task);
        lookup.Add(NorthPoleZip, retryCompletion.Task);
        ZipLookupCache cache = new(lookup);
        InvalidOperationException failure = new("Testing Suite Lookup Failed - for testing");
        
        Task<Location> firstRequest = cache.GetAsync(NorthPoleZip, TestContext.CancellationToken);
        Task<Location> secondRequest = cache.GetAsync(NorthPoleZip, TestContext.CancellationToken);
        
        firstCompletion.SetException(failure);
        
        InvalidOperationException firstException = 
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => firstRequest);
        
        InvalidOperationException secondException =
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => secondRequest);
        
        Assert.AreSame(failure, firstException);
        Assert.AreSame(failure, secondException);
        Assert.AreEqual(1, lookup.CallCount(NorthPoleZip));
        
        Task<Location> retryRequest = cache.GetAsync(NorthPoleZip, TestContext.CancellationToken);
        retryCompletion.SetResult(_northPole);
        Location retryResult = await retryRequest;
        
        Assert.AreEqual(_northPole, retryResult);
        Assert.AreEqual(2, lookup.CallCount(NorthPoleZip));
        Assert.AreEqual(2, cache.Misses);
        Assert.AreEqual(1, cache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_LookupThrowsBeforeReturningTask_RetriesOnNextRequest()
    {
        TaskCompletionSource<Location> retryCompletion = NewCompletionSource();
        InvalidOperationException failure = new("Testing Suite Lookup Failed - for testing");
        FakeZipLookup lookup = new();
        lookup.AddThrow(NorthPoleZip, failure);
        lookup.Add(NorthPoleZip, retryCompletion.Task);
        ZipLookupCache cache = new(lookup);
        
        InvalidOperationException observedException =
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => 
                cache.GetAsync(NorthPoleZip, TestContext.CancellationToken));
        
        Task<Location> retryRequest = cache.GetAsync(NorthPoleZip, TestContext.CancellationToken);
        retryCompletion.SetResult(_northPole);
        Location retryResult = await retryRequest;
        
        Assert.AreSame(failure, observedException);
        Assert.AreEqual(_northPole, retryResult);
        Assert.AreEqual(2, lookup.CallCount(NorthPoleZip));
    }
    
    [TestMethod]
    public async Task GetAsync_OneCallerCancels_OtherCallerReceivesResultAndCacheStillWorks()
    {
        TaskCompletionSource<Location> completion = NewCompletionSource();
        FakeZipLookup lookup = new();
        lookup.Add(NorthPoleZip, completion.Task);
        ZipLookupCache cache = new(lookup);
        using CancellationTokenSource cancellation = new();
        
        Task<Location> canceledRequest = cache.GetAsync(NorthPoleZip, cancellation.Token);
        Task<Location> waitingRequest = cache.GetAsync(NorthPoleZip, TestContext.CancellationToken);
        
        await cancellation.CancelAsync();
        
        await AssertCanceled(canceledRequest);
        
        Assert.IsFalse(waitingRequest.IsCompleted);
        
        completion.SetResult(_northPole);
        Location waitingResult = await waitingRequest;
        Location cachedResult = await cache.GetAsync(NorthPoleZip, TestContext.CancellationToken);
        
        Assert.AreEqual(_northPole, waitingResult);
        Assert.AreEqual(_northPole, cachedResult);
        Assert.AreEqual(1, lookup.CallCount(NorthPoleZip));
    }
    
    [TestMethod]
    public async Task GetAsync_CanceledLookup_RetriesOnNextRequest()
    {
        TaskCompletionSource<Location> firstCompletion = NewCompletionSource();
        TaskCompletionSource<Location> retryCompletion = NewCompletionSource();
        FakeZipLookup lookup = new();
        lookup.Add(NorthPoleZip, firstCompletion.Task);
        lookup.Add(NorthPoleZip, retryCompletion.Task);
        ZipLookupCache cache = new(lookup);
        
        Task<Location> first = cache.GetAsync(NorthPoleZip, TestContext.CancellationToken);
        firstCompletion.SetCanceled(TestContext.CancellationToken);
        await AssertCanceled(first);
        
        Task<Location> retry = cache.GetAsync(NorthPoleZip, TestContext.CancellationToken);
        retryCompletion.SetResult(_northPole);
        Location result = await retry;
        
        Assert.AreEqual(_northPole, result);
        Assert.AreEqual(2, lookup.CallCount(NorthPoleZip));
        Assert.AreEqual(2, cache.Misses);
    }
    
    [TestMethod]
    public async Task GetAsync_AlreadyCanceledToken_DoesNotStartLookup()
    {
        FakeZipLookup lookup = new();
        ZipLookupCache cache = new(lookup);
        using CancellationTokenSource cancellation = new();
        await cancellation.CancelAsync();
        
        Task<Location> request = cache.GetAsync(NorthPoleZip, cancellation.Token);
        await AssertCanceled(request);
        
        Assert.AreEqual(0, lookup.CallCount(NorthPoleZip));
        Assert.AreEqual(0, cache.Misses);
        Assert.AreEqual(0, cache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_OneThousandRequestsAcrossZips_RecordsOneMissPerZip()
    {
        const int requestCount = 1000;
        TaskCompletionSource<Location> northPoleCompletionSource = NewCompletionSource();
        TaskCompletionSource<Location> smokeyBearCompletionSource = NewCompletionSource();

        TaskCompletionSource<bool> allStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        
        FakeZipLookup lookup = new();
        lookup.Add(NorthPoleZip, northPoleCompletionSource.Task);
        lookup.Add(SmokeyBearZip, smokeyBearCompletionSource.Task);
        ZipLookupCache cache = new(lookup);
        
        int startedCount = 0;
        Task<Location>[] requests = new Task<Location>[requestCount];
        
        for (int i = 0; i < requestCount; i++)
        {
            string zipCode = (i % 2 == 0) ? NorthPoleZip : SmokeyBearZip;
            
            requests[i] = Task.Run(async () =>
            {
                Task<Location> request = cache.GetAsync(zipCode, TestContext.CancellationToken);
                
                if (Interlocked.Increment(ref startedCount) == requestCount)
                {
                    allStarted.SetResult(true);
                }
                return await request;
            }, TestContext.CancellationToken);
        }
        
        await allStarted.Task.WaitAsync(TestContext.CancellationToken);
        northPoleCompletionSource.SetResult(_northPole);
        smokeyBearCompletionSource.SetResult(_smokeyBear);
        
        Location[] results = await Task.WhenAll(requests);
        
        for (int i = 0; i < results.Length; i++)
        {
            Location expected = (i % 2 == 0) ? _northPole : _smokeyBear;
            Assert.AreEqual(expected, results[i]);
        }
        
        Assert.AreEqual(1, lookup.CallCount(NorthPoleZip));
        Assert.AreEqual(1, lookup.CallCount(SmokeyBearZip));
        Assert.AreEqual(2, cache.Misses);
        Assert.AreEqual(requestCount - 2, cache.Hits);
        Assert.AreEqual(requestCount, cache.Hits + cache.Misses);
    }

    private static TaskCompletionSource<Location> NewCompletionSource() => 
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static async Task AssertCanceled(Task<Location> request)
    {
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await request);
        
        Assert.IsTrue(request.IsCanceled);
    }

    private class FakeZipLookup : IZipLookup
    {
        private readonly Lock _lock = new();
        
        private readonly Dictionary<string, Queue<Func<Task<Location>>>> _responses = new();
        private readonly Dictionary<string, int> _callCounts = new();

        public void Add(string zipCode, Task<Location> result)
        {
            AddResponse(zipCode, () => result);
        }

        public void AddThrow(string zipCode, Exception exception)
        {
            AddResponse(zipCode, () => throw exception);
        }

        public int CallCount(string zipCode)
        {
            lock (_lock)
            {
                return _callCounts.GetValueOrDefault(zipCode);
            }
        }

        public Task<Location> LookupAsync(string zipCode, 
            CancellationToken cancellationToken = default)
        {
            Func<Task<Location>> response;
            
            lock (_lock)
            {
                _callCounts[zipCode] = _callCounts.GetValueOrDefault(zipCode) + 1;
                
                if (!_responses.TryGetValue(zipCode, out Queue<Func<Task<Location>>>? responses) || responses.Count == 0)
                {
                    throw new InvalidOperationException("You messed up buddy");
                }
                response = responses.Dequeue();
            }
            return response();
        }
        
        private void AddResponse(string zipCode, Func<Task<Location>> response)
        {
            lock (_lock)
            {
                if (!_responses.TryGetValue(zipCode, out Queue<Func<Task<Location>>>? responses))
                {
                    responses = new Queue<Func<Task<Location>>>();
                    _responses[zipCode] = responses;
                }
                responses.Enqueue(response);
            }
        }
    }
}