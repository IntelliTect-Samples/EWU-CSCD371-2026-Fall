using System.Net;

namespace Assignment.Tests;

// NOTE: the two failure tests wait on HttpClientWrapper's real retry jitter (up to ~3 seconds each).
[TestClass]
public sealed class ImporterTests
{
    private const string Header = "First,Last,Email,Zip";

    // ---- Download failed -----------------------------------------------------

    [TestMethod]
    public async Task ImportPeopleAsyncRequestFailsThrowsWithReasonAndInnerException()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Http.Status(HttpStatusCode.InternalServerError)));
        var importer = new Importer(Http.Wrapper(handler));

        var ex = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            importer.ImportPeopleAsync("someone", CancellationToken.None));

        Assert.Contains(Reasons.RequestFailed, ex.Message);
        Assert.IsInstanceOfType<HttpRequestException>(ex.InnerException);
    }

    [TestMethod]
    public async Task ImportPeopleAsyncEmptyResponseThrowsWithNoInnerException()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok("   ")));
        var importer = new Importer(Http.Wrapper(handler));

        var ex = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            importer.ImportPeopleAsync("someone", CancellationToken.None));

        StringAssert.Contains(ex.Message, Reasons.EmptyResponse);
        Assert.IsNull(ex.InnerException);
    }


    // ---- Download succeeded --------------------------------------------------

    [TestMethod]
    public async Task ImportPeopleAsyncValidCsvReturnsParsedPeople()
    {
        var csv = $"{Header}\nJohn,Doe,john@x.com,99201\nJane,Smith,jane@x.com,99202";
        var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok(csv)));
        var importer = new Importer(Http.Wrapper(handler));

        var result = await importer.ImportPeopleAsync("someone", CancellationToken.None);

        Assert.IsEmpty(result.Rejections);
        Assert.HasCount(2, result.People);
        Assert.AreEqual(new Person(2, "John", "Doe", "john@x.com", "99201"), result.People[0]);
        Assert.AreEqual(new Person(3, "Jane", "Smith", "jane@x.com", "99202"), result.People[1]);
    }

    [TestMethod]
    public async Task ImportPeopleAsyncMixedCsvReturnsPeopleAndRejections()
    {
        var csv = $"{Header}\nJohn,Doe,john@x.com,99201\nBad,Row";
        var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok(csv)));
        var importer = new Importer(Http.Wrapper(handler));

        var result = await importer.ImportPeopleAsync("someone", CancellationToken.None);

        Assert.HasCount(1, result.People);
        Assert.HasCount(1, result.Rejections);
        Assert.AreEqual(new Rejection(3, "Bad,Row", Reasons.WrongFieldCount), result.Rejections[0]);
    }

    [TestMethod]
    public async Task ImportPeopleAsyncHeaderOnlyCsvReturnsEmptyResult()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok(Header)));
        var importer = new Importer(Http.Wrapper(handler));

        var result = await importer.ImportPeopleAsync("someone", CancellationToken.None);

        Assert.IsEmpty(result.People);
        Assert.IsEmpty(result.Rejections);
    }

    // ---- Wrapper interaction -------------------------------------------------

    [TestMethod]
    public async Task ImportPeopleAsyncRequestsEscapedUserPath()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok(Header)));

        _ = await new Importer(Http.Wrapper(handler)).ImportPeopleAsync("octo cat", CancellationToken.None);

        Assert.HasCount(1, handler.Paths);
        Assert.AreEqual("/people/octo%20cat", handler.Paths[0]);
    }

    [TestMethod]
    public async Task ImportPeopleAsyncCancelledPropagatesOperationCanceled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok(Header)));

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            new Importer(Http.Wrapper(handler)).ImportPeopleAsync("someone", cts.Token));
    }
}