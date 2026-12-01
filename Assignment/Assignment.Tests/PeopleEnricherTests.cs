using System.Net;

namespace Assignment.Tests;

// NOTE: tests where a zip lookup fails wait on HttpClientWrapper's real retry jitter
[TestClass]
public sealed class PeopleEnricherTests
{
    private static Person MakePerson(int line, string zip = "99201") =>
        new(line, "John", "Doe", "john@aol.com", zip);

    [TestMethod]
    public async Task BuildDownloadFailsRejectsWithWrapperReason()
    {
        var person = MakePerson(2);
        var handler = new FakeHandler((_, _) => Task.FromResult(Http.Status(HttpStatusCode.InternalServerError)));

        var (people, rejections) = await PeopleEnricher.EnrichPeopleAsync(
            [person], 1, Http.Wrapper(handler), CancellationToken.None);

        Assert.IsEmpty(people);
        Assert.AreEqual(1, rejections.Count);
        Assert.AreEqual(new Rejection(2, person.ToCsvRow(), Reasons.RequestFailed), rejections[0]);
    }

    [TestMethod]
    public async Task BuildValidLocationProducesEnrichedRow()
    {
        var person = MakePerson(2);
        var expected = new EnrichedPerson(person, new("Spokane", "WA"));
        var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok("\"Spokane\",\"WA\"")));

        var (people, rejections) = await PeopleEnricher.EnrichPeopleAsync(
            [person], 1, Http.Wrapper(handler), CancellationToken.None);

        Assert.IsEmpty(rejections);
        Assert.AreEqual(1, people.Count);
        Assert.AreEqual(expected.ToCsvRow(), people[0].ToCsvRow());
        Assert.AreEqual(1, handler.Paths.Count);
        Assert.AreEqual("/people/zip/99201", handler.Paths[0]);
    }

    [TestMethod]
    [DataRow("Spokane", "Location must contain exactly two comma-separated values.")]
    [DataRow(",WA", "City is required.")]
    [DataRow("Spokane,", "State is required.")]
    [DataRow("Spokane,Washington", "State must be a 2-letter code.")]
    public async Task BuildUnparseableLocationRejectsWithParserError(string locationCsv, string expectedError)
    {
        var person = MakePerson(3);
        var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok(locationCsv)));

        var (people, rejections) = await PeopleEnricher.EnrichPeopleAsync(
            [person], 1, Http.Wrapper(handler), CancellationToken.None);

        Assert.IsEmpty(people);
        Assert.AreEqual(1, rejections.Count);
        Assert.AreEqual(new Rejection(3, person.ToCsvRow(), expectedError), rejections[0]);
    }

    [TestMethod]
    public async Task BuildNoPeopleReturnsEmptyAndNeverDownloads()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok("Spokane,WA")));

        var (people, rejections) = await PeopleEnricher.EnrichPeopleAsync(
            [], 1, Http.Wrapper(handler), CancellationToken.None);

        Assert.IsEmpty(people);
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

        var (people, rejections) = await PeopleEnricher.EnrichPeopleAsync(
            [p1, p2, p3, p4], 1, Http.Wrapper(handler), CancellationToken.None);

        var expectedRows = new[]
        {
            new EnrichedPerson(p1, new("Spokane", "WA")).ToCsvRow(),
            new EnrichedPerson(p4, new("Cheney", "WA")).ToCsvRow(),
        };
        CollectionAssert.AreEqual(expectedRows, people.Select(p => p.ToCsvRow()).ToArray());

        var expectedRejections = new[]
        {
            new Rejection(3, p2.ToCsvRow(), Reasons.RequestFailed),
            new Rejection(4, p3.ToCsvRow(), "Location must contain exactly two comma-separated values."),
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

        var (_, rejections) = await PeopleEnricher.EnrichPeopleAsync(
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

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            PeopleEnricher.EnrichPeopleAsync([MakePerson(2)], 1, Http.Wrapper(handler), cts.Token));

        Assert.IsEmpty(handler.Paths);
    }

    [TestMethod]
    public async Task BuildUnexpectedExceptionPropagatesAndReleasesLimiter()
    {
        var handler = new FakeHandler((_, _) => throw new InvalidOperationException("boom"));

        var task = PeopleEnricher.EnrichPeopleAsync(
            [MakePerson(2), MakePerson(3)], 1, Http.Wrapper(handler), CancellationToken.None);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.AreEqual(2, handler.Paths.Count);
    }
}
