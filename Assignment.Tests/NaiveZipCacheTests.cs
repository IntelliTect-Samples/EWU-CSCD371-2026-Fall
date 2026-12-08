namespace Assignment.Tests;

[TestClass]
public class NaiveZipCacheTests
{
    [TestMethod]
    public async Task GetAsync_WhenStartingALookup_CompletesOnCompleteCall()
    {
        FakeZipLookup lookup = new();
        NaiveZipCache cache = new(lookup);
        Location location = new(City: "North Pole", State: "AK");
        
        Task<Location> request = cache.GetAsync("99705", TestContext.CancellationToken);
        
        // task is still undergoing the lookup
        Assert.IsFalse(request.IsCompleted);
        
        // we can define when the task should actually complete.
        lookup.Complete(location);
        await request;
        
        // now the task should be completed.
        Assert.IsTrue(request.IsCompleted);
    }
    
    [TestMethod]
    public async Task GetAsync_WithOneLookup_CallsLookupOnce()
    {
        FakeZipLookup lookup = new();
        NaiveZipCache cache = new(lookup);
        Location location = new(City: "North Pole", State: "AK");

        Task<Location> request = cache.GetAsync("99705", TestContext.CancellationToken);
        lookup.Complete(location);
        await request;
        
        // ensure lookup was called once with this zip code
        Assert.AreEqual(1, lookup.CallCount);
        
        // cache should not have had this zip lookup before, so one miss and no hits
        Assert.AreEqual(1, cache.Misses);
        Assert.AreEqual(0, cache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_SameZipLookupOneAfterTheOther_CallsLookupAsyncOnce()
    {
        FakeZipLookup lookup = new();
        NaiveZipCache cache = new(lookup);
        Location location = new(City: "North Pole", State: "AK");
        
        Task<Location> request1 = cache.GetAsync("99705", TestContext.CancellationToken);
        lookup.Complete(location);
        
        // NOTE: this test waits on first result prior to making second request.
        await request1;
        
        Task<Location> request2 = cache.GetAsync("99705", TestContext.CancellationToken);
        await request2;
        
        Assert.AreEqual(1, lookup.CallCount);
        Assert.AreEqual(1, cache.Misses);
        Assert.AreEqual(1, cache.Hits);
    }
    
    // [TestMethod]
    // public async Task GetAsync_SameZipLookupRequestedPriorToCompletion_CallsLookupAsyncOnce()
    // {
    //     FakeZipLookup lookup = new();
    //     NaiveZipCache cache = new(lookup);
    //     Location location = new(City: "North Pole", State: "AK");
    //     
    //     // NOTE: now both tasks are sent prior to a completion.
    //     Task<Location> request1 = cache.GetAsync("99705", TestContext.CancellationToken);
    //     Task<Location> request2 = cache.GetAsync("99705", TestContext.CancellationToken);
    //     
    //     lookup.Complete(location);
    //     
    //     await request1;
    //     await request2;
    //     
    //     // these are the expected failure points for unsafe thread behavior detection.
    //     // when two of the same zips are requested:
    //     
    //     // the cache should only have called the lookup exactly 1 time (reporting 2 here)
    //     Assert.AreEqual(1, lookup.CallCount);
    //     
    //     // the cache should have recorded exactly 1 hit (reporting 0 here)
    //     Assert.AreEqual(1, cache.Hits);
    //     
    //     // the cache should have recorded exactly 1 miss (reporting 2 here)
    //     Assert.AreEqual(1, cache.Misses);
    // }
    
    private class FakeZipLookup : IZipLookup
    {
        private readonly TaskCompletionSource<Location> _tcs = new();
        
        /// <summary>
        /// Property to track how many times the lookup was called.
        /// Used because the Cache calls LookupAsync only when it does not have a zip cached.
        /// If the zip was cached, it returns the cached value and does not call LookupAsync.
        /// </summary>
        public int CallCount { get; private set; }
        
        public Task<Location> LookupAsync(string zipCode, 
            CancellationToken cancellationToken = default)
        {
            // increment the call count so we know when the cache is calling the lookup or using the cache.
            CallCount++;
            return _tcs.Task;          
        }
        
        /// <summary>
        /// Used to complete the lookup task with the given location as result.
        /// Used in place of a Task.Delay or similar so that we can control when the lookup task completes.
        /// </summary>
        /// <param name="location">
        /// The location to return from the lookup task.
        /// </param>
        public void Complete(Location location)
        {
            _tcs.SetResult(location);
        }
    }

    public TestContext TestContext { get; set; } = null!;
}