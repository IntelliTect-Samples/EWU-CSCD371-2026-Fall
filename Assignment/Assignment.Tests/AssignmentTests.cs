using Assignment;

namespace AssignmentTests;

[TestClass]
public sealed class NaiveZipCacheTests
{
    private sealed class BlockingLookup : IZipLookup
    {
        private int _calls;

        public int Calls => _calls;

        public TaskCompletionSource<Location> Gate { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<Location> LookupAsync(
            string zipCode,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            return Gate.Task;
        }
    }

    [TestMethod]
    public async Task SameZip_ConcurrentRequests_CauseDuplicateLookups()
    {
        BlockingLookup lookup = new();
        NaiveZipCache cache = new(lookup);

        Task<Location> task1 = cache.GetAsync("99004");
        Task<Location> task2 = cache.GetAsync("99004");

        Assert.AreEqual(1, lookup.Calls);

        lookup.Gate.SetResult(new Location("Cheney", "WA"));

        await Task.WhenAll(task1, task2);
    }
}