namespace Assignment.Tests;

[TestClass]
public sealed class ZipLookupCacheTests
{
    [TestMethod]
    public async Task OverlappingRequestsForSameZipUseOneLookup()
    {
        TaskCompletionSource<Location> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        LookupStub lookup = new((_, _) =>
        {
            Interlocked.Increment(ref calls);
            return gate.Task;
        });
        NaiveZipCache cache = new(lookup);
        Location expected = new("Spokane", "WA");

        Task<Location> first = cache.GetAsync("99201");
        Task<Location> second = cache.GetAsync("99201");
        int callsBeforeRelease = Volatile.Read(ref calls);
        gate.SetResult(expected);

        Assert.AreSame(expected, await first);
        Assert.AreSame(expected, await second);
        Assert.AreEqual(1, callsBeforeRelease);
    }

    private sealed class LookupStub(Func<string, CancellationToken, Task<Location>> lookup) : IZipLookup
    {
        public Task<Location> LookupAsync(string zipCode, CancellationToken cancellationToken = default) =>
            lookup(zipCode, cancellationToken);
    }
}
