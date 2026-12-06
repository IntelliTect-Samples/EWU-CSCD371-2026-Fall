namespace Assignment.Tests;

[TestClass]
public class NaiveZipCacheTests
{
    [TestMethod]
    public async Task GetAsync_SameZipConcurrently_PerformsSingleLookup()
    {
        GatedZipLookup lookup = new();
        NaiveZipCache cache = new(lookup);

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("99201");

        Assert.AreEqual(1, lookup.CallCount);

        Location expected = new("Spokane", "WA");
        lookup.Complete(expected);

        Assert.AreEqual(expected, await first);
        Assert.AreEqual(expected, await second);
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
}
