using System.Net;

namespace Assignment.Tests;

// NOTE: tests where a zip lookup fails wait on HttpClientWrapper's real retry jitter
[TestClass]
public sealed class PeopleEnricherTests
{
    private const string Header = "FirstName,LastName,EmailAddress,ZipCode,City,State";

    private static Person MakePerson(int line, string zip = "99201") =>
        new(line, "John", "Doe", "john@aol.com", zip);


    [TestMethod]
    public async Task BuildDownloadFailsRejectsWithWrapperReason()
    {
        var person = MakePerson(2);
        var handler = new FakeHandler((_, _) => Task.FromResult(Http.Status(HttpStatusCode.InternalServerError)));

        var (csv, rejections) = await PeopleEnricher.BuildEnrichedCsvAsync(
            [person], 1, Http.Wrapper(handler), CancellationToken.None);

        Assert.AreEqual(Header + "\n", csv);
        Assert.HasCount(1, rejections);
        Assert.AreEqual(new Rejection(2, person.ToCsvRow(), Reasons.RequestFailed), rejections[0]);
    }

    [TestMethod]
    public async Task BuildValidLocationProducesEnrichedRow()
    {
        var person = MakePerson(2);
        var expectedRow = new EnrichedPerson(person, new("Spokane", "WA")).ToCsvRow();
        var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok("\"Spokane\",\"WA\"")));

        var (csv, rejections) = await PeopleEnricher.BuildEnrichedCsvAsync(
            [person], 1, Http.Wrapper(handler), CancellationToken.None);

        Assert.IsEmpty(rejections);
        Assert.AreEqual(Header + "\n" + expectedRow, csv);
        Assert.HasCount(1, handler.Paths);
        Assert.AreEqual("/people/zip/99201", handler.Paths[0]);
    }

    [TestMethod]
    [DataRow("Spokane", "requires 2 tokens")]
    [DataRow(",WA", "city is missing")]
    [DataRow("Spokane,", "state is missing")]
    [DataRow("Spokane,Washington", "invalid state (should be only 2 characters)")]
    public async Task BuildUnparseableLocationRejectsWithParserError(string locationCsv, string expectedError)
    {
        var person = MakePerson(3);
        var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok(locationCsv)));

        var (csv, rejections) = await PeopleEnricher.BuildEnrichedCsvAsync(
            [person], 1, Http.Wrapper(handler), CancellationToken.None);

        Assert.AreEqual(Header + "\n", csv);
        // Note: this path uses person.ToString(), the failure path uses person.ToCsvRow().
        Assert.HasCount(1, rejections);
        Assert.AreEqual(new Rejection(3, person.ToString(), expectedError), rejections[0]);
    }

    [TestMethod]
    public async Task BuildNoPeopleReturnsHeaderOnlyAndNeverDownloads()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok("Spokane,WA")));

        var (csv, rejections) = await PeopleEnricher.BuildEnrichedCsvAsync(
            [], 1, Http.Wrapper(handler), CancellationToken.None);

        Assert.AreEqual(Header + "\n", csv);
        Assert.IsEmpty(rejections);
        Assert.IsEmpty(handler.Paths);
    }

    [TestMethod]
    public async Task BuildMixedResultsSplitsRowsAndRejectionsPreservingOrder()
    {
        var p1 = MakePerson(2, "99201");   // success
        var p2 = MakePerson(3, "00000");   // download fails
        var p3 = MakePerson(4, "99203");   // bad location
        var p4 = MakePerson(5, "99204");   // success

        var handler = new FakeHandler((req, _) =>
        {
            var zip = req.RequestUri!.AbsolutePath.Split('/').Last();
            return Task.FromResult(zip switch
            {
                "99201" => Http.Ok("Spokane,WA"),
                "00000" => Http.Status(HttpStatusCode.InternalServerError),
                "99203" => Http.Ok("Nowhere"),
                _ => Http.Ok("Cheney,WA"),
            });
        });

        var (csv, rejections) = await PeopleEnricher.BuildEnrichedCsvAsync(
            [p1, p2, p3, p4], 1, Http.Wrapper(handler), CancellationToken.None);

        var expectedRows = new[]
        {
            new EnrichedPerson(p1, new("Spokane", "WA")).ToCsvRow(),
            new EnrichedPerson(p4, new("Cheney", "WA")).ToCsvRow(),
        };
        Assert.AreEqual(Header + "\n" + string.Join('\n', expectedRows), csv);

        var expectedRejections = new[]
        {
            new Rejection(3, p2.ToCsvRow(), Reasons.RequestFailed),
            new Rejection(4, p3.ToString(), "requires 2 tokens"),
        };
        CollectionAssert.AreEqual(expectedRejections, rejections.ToArray());
    }

    [TestMethod]
    public async Task BuildMaxActiveOneNeverRunsDownloadsConcurrently()
    {
        int active = 0, maxSeen = 0;
        var handler = new FakeHandler(async (_, ct) =>
        {
            var now = Interlocked.Increment(ref active);
            maxSeen = Math.Max(maxSeen, now);
            await Task.Delay(25, ct);
            Interlocked.Decrement(ref active);
            return Http.Ok("Spokane,WA");
        });

        var people = Enumerable.Range(2, 4).Select(i => MakePerson(i)).ToList();

        var (_, rejections) = await PeopleEnricher.BuildEnrichedCsvAsync(
            people, 1, Http.Wrapper(handler), CancellationToken.None);

        Assert.IsEmpty(rejections);
        Assert.AreEqual(1, maxSeen);
    }

    [TestMethod]
    public async Task BuildAlreadyCancelledThrowsOperationCancelled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok("Spokane,WA")));

        // ThrowsAsync (not ThrowsExactlyAsync) so TaskCanceledException also passes.
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            PeopleEnricher.BuildEnrichedCsvAsync([MakePerson(2)], 1, Http.Wrapper(handler), cts.Token));

        Assert.IsEmpty(handler.Paths);
    }

    [TestMethod]
    public async Task BuildUnexpectedExceptionPropagatesAndReleasesLimiter()
    {
        // limit = 1 with two people: if the first failure didn't release the
        // semaphore in `finally`, the second download would hang forever.
        var handler = new FakeHandler((_, _) => throw new InvalidOperationException("boom"));

        var task = PeopleEnricher.BuildEnrichedCsvAsync(
            [MakePerson(2), MakePerson(3)], 1, Http.Wrapper(handler), CancellationToken.None);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.HasCount(2, handler.Paths);
    }
}