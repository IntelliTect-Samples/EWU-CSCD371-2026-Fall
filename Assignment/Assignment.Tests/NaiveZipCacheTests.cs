namespace Assignment.Tests;

[TestClass]
public class NaiveZipCacheTests
{
    [TestMethod]
    public async Task GetAsync_CalledConcurrently_OneLookup() // should fail
    {
        FakeZipLookup fakeZipLookup = new() { MaxThreads = 2 };
        NaiveZipCache naiveZipCache = new(fakeZipLookup);

        Task<Location> task1 = Task.Run(() => naiveZipCache.GetAsync("12345", CancellationToken.None));
        Task<Location> task2 = Task.Run(() => naiveZipCache.GetAsync("12345", CancellationToken.None));

        var finished = await Task.WhenAll(task1, task2);

        Assert.IsNotNull(finished);
        Assert.AreEqual(1, fakeZipLookup.CallCount);
    }
}