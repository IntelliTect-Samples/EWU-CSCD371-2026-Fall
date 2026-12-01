using System.Net;

using ForceConnector.Core.Interfaces;
using ForceConnector.Core.Models;
using ForceConnector.Core.Services;
using Moq;

namespace ForceConnector.Tests;

[TestClass]
public class EnrichAndResilienceTester
{
    [TestMethod]
    public async Task EnrichAsyncPropagatesCallerCancellation()
    {
        Mock<IPeopleClient> peopleClient = new();
        Mock<ILocationClient> locationClient = new();

        peopleClient
            .Setup(client =>
                client.DownloadPeopleCsvAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                """
            FirstName,LastName,EmailAddress,ZipCode
            Mateo,Edwards,mateo@test.com,99201
            """);

        locationClient
            .Setup(client =>
                client.LookupAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(
                new OperationCanceledException());

        PeopleEnricher enricher =
            new(
                peopleClient.Object,
                locationClient.Object,
                new CsvParser());

        using CancellationTokenSource cts = new();

        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => enricher.EnrichAsync(
                "Mateo",
                cts.Token));
    }
    [TestMethod]
    public async Task EnrichAsyncRejectsInvalidLocation()
    {
        Mock<IPeopleClient> peopleClient = new();
        Mock<ILocationClient> locationClient = new();

        peopleClient
            .Setup(client =>
                client.DownloadPeopleCsvAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                """
            FirstName,LastName,EmailAddress,ZipCode
            Mateo,Edwards,mateo@test.com,99201
            """);

        locationClient
            .Setup(client =>
                client.LookupAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                new Location
                {
                    City = "Spokane",
                    State = "Washington"
                });

        PeopleEnricher enricher =
            new(
                peopleClient.Object,
                locationClient.Object,
                new CsvParser());

        EnrichmentResult result =
            await enricher.EnrichAsync(
                "Mateo",
                CancellationToken.None);

        Assert.HasCount(0, result.People);
        Assert.HasCount(1, result.Rejections);

        StringAssert.Contains(
            result.Rejections[0].Reason,
            "two-letter abbreviation");
    }
    [TestMethod]
    public async Task EnrichAsyncReportsHttpFailure()
    {
        Mock<IPeopleClient> peopleClient = new();
        Mock<ILocationClient> locationClient = new();

        peopleClient
            .Setup(client =>
                client.DownloadPeopleCsvAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                """
            FirstName,LastName,EmailAddress,ZipCode
            Mateo,Edwards,mateo@test.com,99201
            """);

        locationClient
            .Setup(client =>
                client.LookupAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(
                new HttpRequestException(
                    "Server exploded"));

        PeopleEnricher enricher =
            new(
                peopleClient.Object,
                locationClient.Object,
                new CsvParser());

        EnrichmentResult result =
            await enricher.EnrichAsync(
                "Mateo",
                CancellationToken.None);

        Assert.HasCount(1, result.Rejections);

        StringAssert.Contains(
            result.Rejections[0].Reason,
            "Server exploded");
    }
    [TestMethod]
    public async Task EnrichAsyncReportsSpecificValidationError()
    {
        Mock<IPeopleClient> peopleClient = new();
        Mock<ILocationClient> locationClient = new();

        peopleClient
            .Setup(client =>
                client.DownloadPeopleCsvAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                """
            FirstName,LastName,EmailAddress,ZipCode
            ,Edwards,mateo@test.com,99201
            """);

        PeopleEnricher enricher =
            new(
                peopleClient.Object,
                locationClient.Object,
                new CsvParser());

        EnrichmentResult result =
            await enricher.EnrichAsync(
                "Mateo",
                CancellationToken.None);

        Assert.HasCount(1, result.Rejections);

        StringAssert.Contains(
            result.Rejections[0].Reason,
            "First name is required");
    }

    private const string Header =
        "FirstName,LastName,EmailAddress,ZipCode\r\n";

    private const string OnePersonCsv =
        Header + "Mateo,Edwards,mateo@test.com,99201\r\n";

    [TestMethod]
    public async Task EnrichAsyncFailsWhenPeopleDownloadKeepsFailing()
    {
        Mock<IPeopleClient> peopleClient = new();
        Mock<ILocationClient> locationClient = new();

        peopleClient
            .Setup(client =>
                client.DownloadPeopleCsvAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(
                new HttpRequestException("People endpoint is down."));

        PeopleEnricher enricher =
            new(
                peopleClient.Object,
                locationClient.Object,
                new CsvParser());

        await Assert.ThrowsAsync<HttpRequestException>(
            () => enricher.EnrichAsync(
                "Mateo",
                CancellationToken.None));

        peopleClient.Verify(
            client => client.DownloadPeopleCsvAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Exactly(RetryPolicy.MaxAttempts));

        locationClient.Verify(
            client => client.LookupAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Never());
    }

    [TestMethod]
    public async Task EnrichAsyncRetriesPeopleDownloadAfterTransientFailures()
    {
        Mock<IPeopleClient> peopleClient = new();

        peopleClient
            .SetupSequence(client =>
                client.DownloadPeopleCsvAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("418"))
            .ThrowsAsync(new TaskCanceledException("Timed out."))
            .ReturnsAsync(OnePersonCsv)
            .ReturnsAsync(OnePersonCsv);

        PeopleEnricher enricher =
            new(
                peopleClient.Object,
                CreateLocationClient().Object,
                new CsvParser());

        EnrichmentResult result =
            await enricher.EnrichAsync(
                "Mateo",
                CancellationToken.None);

        Assert.HasCount(1, result.People);
        Assert.IsEmpty(result.Rejections);
    }

    [TestMethod]
    public async Task EnrichAsyncDiscardsPeopleCsvThatDoesNotRepeat()
    {
        // The people endpoint's InvalidData mode swaps in random ZIP
        // codes, so a download is only trusted once it repeats.
        Mock<IPeopleClient> peopleClient = new();

        peopleClient
            .SetupSequence(client =>
                client.DownloadPeopleCsvAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(Header + "Mateo,Edwards,mateo@test.com,48895\r\n")
            .ReturnsAsync(OnePersonCsv)
            .ReturnsAsync(OnePersonCsv);

        PeopleEnricher enricher =
            new(
                peopleClient.Object,
                CreateLocationClient().Object,
                new CsvParser());

        EnrichmentResult result =
            await enricher.EnrichAsync(
                "Mateo",
                CancellationToken.None);

        Assert.HasCount(1, result.People);
        Assert.AreEqual("99201", result.People[0].ZipCode);
    }

    [TestMethod]
    public async Task EnrichAsyncAcceptsPeopleCsvThatRepeatsAfterACorruptDownload()
    {
        Mock<IPeopleClient> peopleClient = new();

        peopleClient
            .SetupSequence(client =>
                client.DownloadPeopleCsvAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(OnePersonCsv)
            .ReturnsAsync(Header + "Mateo,Edwards,mateo@test.com,48895\r\n")
            .ReturnsAsync(OnePersonCsv);

        PeopleEnricher enricher =
            new(
                peopleClient.Object,
                CreateLocationClient().Object,
                new CsvParser());

        EnrichmentResult result =
            await enricher.EnrichAsync(
                "Mateo",
                CancellationToken.None);

        Assert.HasCount(1, result.People);
        Assert.AreEqual("99201", result.People[0].ZipCode);

        peopleClient.Verify(
            client => client.DownloadPeopleCsvAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Exactly(3));
    }

    [TestMethod]
    public async Task EnrichAsyncFailsWhenPeopleCsvNeverRepeats()
    {
        Mock<IPeopleClient> peopleClient = new();
        int downloads = 0;

        peopleClient
            .Setup(client =>
                client.DownloadPeopleCsvAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                downloads++;
                return Header + $"Mateo,Edwards,mateo@test.com,{10000 + downloads}\r\n";
            });

        PeopleEnricher enricher =
            new(
                peopleClient.Object,
                CreateLocationClient().Object,
                new CsvParser());

        await Assert.ThrowsAsync<InvalidDataException>(
            () => enricher.EnrichAsync(
                "Mateo",
                CancellationToken.None));
    }

    [TestMethod]
    public async Task EnrichAsyncRetriesLookupAfterEveryTransientFailureMode()
    {
        Mock<ILocationClient> locationClient = new();

        locationClient
            .SetupSequence(client =>
                client.LookupAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("418", null, (HttpStatusCode)418))
            .ThrowsAsync(new InvalidDataException("BAD_DATA"))
            .ThrowsAsync(new TaskCanceledException("Timed out."))
            .ReturnsAsync(new Location { City = "SPOKANE", State = "WA" });

        PeopleEnricher enricher =
            new(
                CreatePeopleClient(OnePersonCsv).Object,
                locationClient.Object,
                new CsvParser());

        EnrichmentResult result =
            await enricher.EnrichAsync(
                "Mateo",
                CancellationToken.None);

        Assert.HasCount(1, result.People);
        Assert.AreEqual("SPOKANE", result.People[0].City);
        Assert.AreEqual("WA", result.People[0].State);
        Assert.IsEmpty(result.Rejections);
    }

    [TestMethod]
    public async Task EnrichAsyncRejectsUnknownZipWithoutRetrying()
    {
        Mock<ILocationClient> locationClient = new();

        locationClient
            .Setup(client =>
                client.LookupAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(
                new HttpRequestException(
                    "Not found.",
                    null,
                    HttpStatusCode.NotFound));

        PeopleEnricher enricher =
            new(
                CreatePeopleClient(OnePersonCsv).Object,
                locationClient.Object,
                new CsvParser());

        EnrichmentResult result =
            await enricher.EnrichAsync(
                "Mateo",
                CancellationToken.None);

        Assert.IsEmpty(result.People);
        Assert.HasCount(1, result.Rejections);
        Assert.AreEqual(
            RejectionCategories.ZipNotFound,
            result.Rejections[0].Category);

        locationClient.Verify(
            client => client.LookupAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Once());
    }

    [TestMethod]
    public async Task EnrichAsyncRejectsPersonWhenLookupKeepsTimingOut()
    {
        Mock<ILocationClient> locationClient = new();

        locationClient
            .Setup(client =>
                client.LookupAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TaskCanceledException("Timed out."));

        PeopleEnricher enricher =
            new(
                CreatePeopleClient(OnePersonCsv).Object,
                locationClient.Object,
                new CsvParser());

        EnrichmentResult result =
            await enricher.EnrichAsync(
                "Mateo",
                CancellationToken.None);

        Assert.IsEmpty(result.People);
        Assert.HasCount(1, result.Rejections);
        Assert.AreEqual(
            RejectionCategories.LookupTimedOut,
            result.Rejections[0].Category);

        locationClient.Verify(
            client => client.LookupAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Exactly(RetryPolicy.MaxAttempts));
    }

    [TestMethod]
    public async Task EnrichAsyncPropagatesUnexpectedExceptions()
    {
        Mock<ILocationClient> locationClient = new();

        locationClient
            .Setup(client =>
                client.LookupAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Bug."));

        PeopleEnricher enricher =
            new(
                CreatePeopleClient(OnePersonCsv).Object,
                locationClient.Object,
                new CsvParser());

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => enricher.EnrichAsync(
                "Mateo",
                CancellationToken.None));
    }

    [TestMethod]
    public async Task EnrichAsyncLimitsConcurrentLookupsAndKeepsOrder()
    {
        string csv = Header + string.Concat(
            Enumerable.Range(0, 30)
                .Select(index =>
                    $"First{index},Last{index},person{index}@test.com,{10000 + index}\r\n"));

        ConcurrencyTrackingLocationClient locationClient = new();

        PeopleEnricher enricher =
            new(
                CreatePeopleClient(csv).Object,
                locationClient,
                new CsvParser());

        EnrichmentResult result =
            await enricher.EnrichAsync(
                "Mateo",
                CancellationToken.None);

        Assert.HasCount(30, result.People);
        Assert.IsGreaterThan(1, locationClient.MaxInFlight);
        Assert.IsLessThanOrEqualTo(10, locationClient.MaxInFlight);

        for (int index = 0; index < result.People.Count; index++)
        {
            Assert.AreEqual(
                $"person{index}@test.com",
                result.People[index].EmailAddress);
            Assert.AreEqual(
                $"City{10000 + index}",
                result.People[index].City);
        }
    }

    [TestMethod]
    public async Task EnrichAsyncReportsEveryRejectionWithItsCategory()
    {
        string csv =
            Header +
            "Mateo,Edwards,mateo@test.com,99201\r\n" +
            "Bad,Email,not-an-email,99201\r\n" +
            "Bad,Zip,zip@test.com,ABCDE\r\n" +
            "Too,Few,columns\r\n" +
            "Ghost,Town,ghost@test.com,99999\r\n" +
            "Lower,Case,lower@test.com,12345\r\n";

        Mock<ILocationClient> locationClient = CreateLocationClient();

        locationClient
            .Setup(client =>
                client.LookupAsync(
                    "99999",
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(
                new HttpRequestException(
                    "Not found.",
                    null,
                    HttpStatusCode.NotFound));

        locationClient
            .Setup(client =>
                client.LookupAsync(
                    "12345",
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Location { City = "Spokane", State = "wa" });

        PeopleEnricher enricher =
            new(
                CreatePeopleClient(csv).Object,
                locationClient.Object,
                new CsvParser());

        EnrichmentResult result =
            await enricher.EnrichAsync(
                "Mateo",
                CancellationToken.None);

        Assert.HasCount(1, result.People);
        Assert.AreEqual("mateo@test.com", result.People[0].EmailAddress);
        Assert.HasCount(5, result.Rejections);

        Dictionary<string, int> counts =
            result.CountRejectionsByCategory()
                .ToDictionary(pair => pair.Key, pair => pair.Value);

        Assert.AreEqual(2, counts[RejectionCategories.InvalidPerson]);
        Assert.AreEqual(1, counts[RejectionCategories.MalformedRow]);
        Assert.AreEqual(1, counts[RejectionCategories.ZipNotFound]);
        Assert.AreEqual(1, counts[RejectionCategories.InvalidLocation]);
    }

    private static Mock<IPeopleClient> CreatePeopleClient(string csv)
    {
        Mock<IPeopleClient> peopleClient = new();

        peopleClient
            .Setup(client =>
                client.DownloadPeopleCsvAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(csv);

        return peopleClient;
    }

    private static Mock<ILocationClient> CreateLocationClient()
    {
        Mock<ILocationClient> locationClient = new();

        locationClient
            .Setup(client =>
                client.LookupAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Location { City = "SPOKANE", State = "WA" });

        return locationClient;
    }
}

/// <summary>
/// A location client that records how many lookups run at once.
/// </summary>
internal sealed class ConcurrencyTrackingLocationClient : ILocationClient
{
    private readonly Lock _gate = new();
    private int _inFlight;

    public int MaxInFlight { get; private set; }

    public async Task<Location> LookupAsync(
        string zipCode,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _inFlight++;
            MaxInFlight = Math.Max(MaxInFlight, _inFlight);
        }

        try
        {
            // Finish in reverse-ish order so the test also proves
            // results are matched to the right people.
            int delay = 40 - (int.Parse(zipCode, System.Globalization.CultureInfo.InvariantCulture) % 10 * 3);

            await Task.Delay(delay, cancellationToken);

            return new Location
            {
                City = $"City{zipCode}",
                State = "WA"
            };
        }
        finally
        {
            lock (_gate)
            {
                _inFlight--;
            }
        }
    }
}
