using Moq;

namespace Assignment.Tests;

[TestClass]
public class ZipCacheTests
{
    [TestMethod]
    public void Constructor_NullArgument_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new ZipCache(null!));
        Assert.AreEqual("lookup", exception.ParamName);
    }

    [TestMethod]
    [DataRow(null!)]
    [DataRow(" ")]
    [DataRow("")]
    public async Task GetAsync_InvalidArgument_Throws(string arg)
    {
        FakeZipLookup fakeZipLookup = new();
        ZipCache zipCache = new(fakeZipLookup);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => zipCache.GetAsync(arg, CancellationToken.None));
        Assert.AreEqual("zipCode", exception.ParamName);
    }


    [TestMethod]
    public async Task GetAsync_CalledConcurrently_OneLookup()
    {
        FakeZipLookup fakeZipLookup = new();
        ZipCache zipCache = new(fakeZipLookup);

        Task<Location> task1 = Task.Run(() => zipCache.GetAsync("12345", CancellationToken.None));
        Task<Location> task2 = Task.Run(() => zipCache.GetAsync("12345", CancellationToken.None));

        var location = new Location("Cheney", "WA");
        await fakeZipLookup.Complete(location);

        var finished = await Task.WhenAll(task1, task2);

        Assert.AreEqual(location, finished[0]);
        Assert.AreEqual(location, finished[1]);
        Assert.HasCount(2, finished);
        Assert.AreEqual(1, fakeZipLookup.CallCount);
        Assert.AreEqual(1, zipCache.Misses);
        Assert.AreEqual(1, zipCache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_CachedLocationReturnsCorrectData()
    {
        Mock<IZipLookup> lookup = new Mock<IZipLookup>();

        var tcs0 = new TaskCompletionSource<Location>();
        var tcs1 = new TaskCompletionSource<Location>();

        var location0 = new Location("Cheney", "WA");
        var location1 = new Location("Spokane", "WA");

        lookup.SetupSequence(x =>
            x.LookupAsync(It.IsAny<string>(),
            It.IsAny<CancellationToken>()))
        .Returns(tcs0.Task)
        .Returns(tcs1.Task);

        ZipCache zipCache = new(lookup.Object);

        var task0 = zipCache.GetAsync("99004", CancellationToken.None);
        var task1 = zipCache.GetAsync("99205", CancellationToken.None);

        tcs0.SetResult(location0);
        tcs1.SetResult(location1);

        var result0 = await task0.ConfigureAwait(false);
        var result1 = await task1.ConfigureAwait(false);

        Assert.AreEqual(location0, result0);
        Assert.AreEqual(location1, result1);

        result0 = await zipCache.GetAsync("99004", CancellationToken.None);
        result1 = await zipCache.GetAsync("99205", CancellationToken.None);

        Assert.AreEqual(location0, result0);
        Assert.AreEqual(location1, result1);

        Assert.AreEqual(2, zipCache.Misses);
        Assert.AreEqual(2, zipCache.Hits);

        lookup.Verify(x => x.LookupAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [TestMethod]
    public async Task GetAsync_ConcurrentLookupsForDifferentZips_DoNotWaitOnEachOther()
    {
        const string zipA = "99212", zipB = "99004";
        Location a = new("Spokane", "WA"), b = new("Cheney", "WA");

        MultipleGatesFakeZipLookup lookup = new();
        ZipCache zipCache = new(lookup);

        Task<Location> taskA = zipCache.GetAsync(zipA, CancellationToken.None);
        Task<Location> taskB = zipCache.GetAsync(zipB, CancellationToken.None);

        Assert.IsTrue(lookup.TryComplete(zipB, b));
        Assert.AreSame(b, await taskB);

        Assert.IsTrue(lookup.IsInFlight(zipA));
        Assert.IsFalse(lookup.IsInFlight(zipB));

        Assert.IsTrue(lookup.TryComplete(zipA, a));
        Assert.AreSame(a, await taskA);

        Assert.AreEqual(2, zipCache.Misses);
        Assert.AreEqual(0, zipCache.Hits);
        Assert.AreEqual(1, lookup.CallCounts[zipA]);
        Assert.AreEqual(1, lookup.CallCounts[zipB]);
    }

    [TestMethod]
    public async Task GetAsync_Fails_ExceptionPropagatesUnmodified()
    {
        var expected = new ArgumentException();

        var lookup = new Mock<IZipLookup>();

        lookup.Setup(
            x => x.LookupAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.FromException<Location>(expected));

        ZipCache zipCache = new(lookup.Object);

        var actual = await Assert.ThrowsAsync<ArgumentException>(() => zipCache.GetAsync("12345", CancellationToken.None));

        Assert.AreSame(expected, actual);
    }

    [TestMethod]
    public async Task GetAsync_FailsOnce_FailedLookupsNotCached()
    {
        var expected = new ArgumentException();
        Location location = new("Cheney", "WA");

        var lookup = new Mock<IZipLookup>();

        ZipCache zipCache = new(lookup.Object);

        lookup.SetupSequence(x => x.LookupAsync(
            It.IsAny<string>(),
            It.IsAny<CancellationToken>()))
            .ThrowsAsync(expected)
            .ReturnsAsync(location);

        var actual = await Assert.ThrowsAsync<ArgumentException>(() => zipCache.GetAsync("12345", CancellationToken.None));

        Assert.AreSame(expected, actual);

        Location result = await zipCache.GetAsync("12345", CancellationToken.None);

        lookup.Verify(x => x.LookupAsync("12345", It.IsAny<CancellationToken>()),
            Times.Exactly(2));

        Assert.AreEqual(2, zipCache.Misses);
    }

    [TestMethod]
    public async Task GetAsync_FailedTask_WaitersDontHang()
    {
        var expectedException = new ArgumentException();

        var tcs = new TaskCompletionSource<Location>();
        Location location = new("Cheney", "WA");

        var lookup = new Mock<IZipLookup>();

        ZipCache zipCache = new(lookup.Object);

        lookup.Setup(x => x.LookupAsync(
            It.IsAny<string>(),
            It.IsAny<CancellationToken>()))
            .Returns(tcs.Task);

        Task<Location> taskA = zipCache.GetAsync("12345", CancellationToken.None);// looking up
        Task<Location> taskB = zipCache.GetAsync("12345", CancellationToken.None);//waiting for a to lookup

        tcs.SetException(expectedException);

        var exception1 = await Assert.ThrowsAsync<ArgumentException>(() => taskA);
        var exception2 = await Assert.ThrowsAsync<ArgumentException>(() => taskB); // doesn't wait for taskA to finish

        lookup.Verify(
            x => x.LookupAsync("12345", It.IsAny<CancellationToken>()),
            Times.Once());

        Assert.AreEqual(1, zipCache.Misses);
        Assert.AreEqual(1, zipCache.Hits);
    }

    [TestMethod]
    public async Task GetAsync_CancellationTokenCancelsOnlyCallersWait()
    {
        CancellationTokenSource cts = new();
        var tcs = new TaskCompletionSource<Location>();

        var lookup = new Mock<IZipLookup>();
        Location location = new("Cheney", "WA");

        ZipCache zipCache = new(lookup.Object);

        lookup.Setup(x => x.LookupAsync(
            It.IsAny<string>(),
            It.IsAny<CancellationToken>()))
            .Returns(tcs.Task);

        Task<Location> taskA = zipCache.GetAsync("12345", CancellationToken.None);
        Task<Location> taskB = zipCache.GetAsync("12345", cts.Token);
        Task<Location> taskC = zipCache.GetAsync("12345", CancellationToken.None);

        cts.Cancel();

        tcs.SetResult(location);

        var resultA = await taskA;
        var cancellationException = await Assert.ThrowsAsync<OperationCanceledException>(() => taskB);
        var resultC = await taskC;

        Assert.AreEqual(1, zipCache.Misses);
        Assert.AreEqual(2, zipCache.Hits);
        Assert.AreEqual(location, resultA);
        Assert.AreEqual(location, resultC);
    }

    [TestMethod]
    public async Task GetAsync_CanceledLookupsNotCached()
    {
        CancellationTokenSource cts = new();
        var tcs = new TaskCompletionSource<Location>();

        var lookup = new Mock<IZipLookup>();
        Location location = new("Cheney", "WA");

        ZipCache zipCache = new(lookup.Object);

        lookup.Setup(x => x.LookupAsync(
            It.IsAny<string>(),
            It.IsAny<CancellationToken>()))
            .Returns((string _, CancellationToken token) => tcs.Task.WaitAsync(token));

        Task<Location> taskA = zipCache.GetAsync("12345", cts.Token);

        cts.Cancel();

        Task<Location> taskB = zipCache.GetAsync("12345", CancellationToken.None);

        tcs.SetResult(location);

        var exception = await Assert.ThrowsAsync<OperationCanceledException>(() => taskA);
        var resultB = await taskB;

        Assert.AreEqual(location, resultB);
        Assert.AreEqual(2, zipCache.Misses);

        lookup.Verify(x => x.LookupAsync("12345", It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [TestMethod]
    public async Task GetAsync_AlreadyCanceledTokenNoNewLookup()
    {
        CancellationTokenSource cts = new();

        var lookup = new Mock<IZipLookup>();
        cts.Cancel();

        ZipCache zipCache = new(lookup.Object);

        var exception = await Assert.ThrowsAsync<OperationCanceledException>(() => zipCache.GetAsync("12345", cts.Token));

        lookup.Verify(x => x.LookupAsync("12345", It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task GetAsync_1000ConcurrentRequests()
    {
        List<string> zipCodes = new() { "23245", "23451", "34512", "54321", "56789", "54345" };

        CancellationTokenSource cts = new();
        var tcs = new TaskCompletionSource<Location>();

        var lookup = new Mock<IZipLookup>();
        Location location = new("Cheney", "WA");

        ZipCache zipCache = new(lookup.Object);

        lookup.Setup(x => x.LookupAsync(
            It.IsAny<string>(),
            It.IsAny<CancellationToken>()))
            .Returns(tcs.Task);

        Task<Location>[] tasks = [.. Enumerable.Range(0, 1000).Select(i => zipCache.GetAsync(zipCodes[i % zipCodes.Count], cts.Token))];

        tcs.SetResult(location);

        var locations = await Task.WhenAll(tasks);

        foreach (string zip in zipCodes)
        {
            lookup.Verify(x => x.LookupAsync(zip, It.IsAny<CancellationToken>()), Times.Once);
        }

        Assert.AreEqual(zipCodes.Count, zipCache.Misses);
        Assert.AreEqual(1000 - zipCodes.Count, zipCache.Hits);
    }

}