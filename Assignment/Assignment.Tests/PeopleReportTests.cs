using System.Net;

namespace Assignment.Tests;

[TestClass]
public sealed class PeopleReportTests
{
    private const string PeopleHeader = "First,Last,Email,Zip";
    private const string ZipPrefix = "/people/zip/";

    private static PeopleZipReport MakeReport(IReadOnlyList<Rejection> rejections, string csv = "") =>
        new() { Rejections = rejections, CsvString = csv };

    // Rejection(lineNumber, row, reason)

    // ======================================================================
    // GetRejectionSummary
    // ======================================================================

    [TestMethod]
    public void GetRejectionSummaryNoRejectionsReturnsNoPeopleRemoved()
    {
        var report = MakeReport([]);

        Assert.AreEqual("No people were removed.", report.GetRejectionSummary());
    }

    [TestMethod]
    public void GetRejectionSummarySingleRejectionFormatsHeaderSummary()
    {
        var report = MakeReport([new Rejection(7, "John,Doe", "wrong field count")]);

        var expected = string.Join('\n',
            "Removed 1 people:",
            "  wrong field count: 1",
            "Details:",
            "  line 7: wrong field count -> John,Doe");

        Assert.AreEqual(expected, report.GetRejectionSummary());
    }

    [TestMethod]
    public void GetRejectionSummaryMultipleReasonsGroupsByReasonMostCommonFirst()
    {
        // Deliberately out of line-number order, and "bad zip" is the most common reason.
        var report = MakeReport(
        [
            new Rejection(5, "row5", "bad zip"),
            new Rejection(3, "row3", "bad zip"),
            new Rejection(4, "row4", "email required"),
        ]);

        var expected = string.Join('\n',
            "Removed 3 people:",
            "  bad zip: 2",
            "  email required: 1",
            "Details:",
            "  line 3: bad zip -> row3",
            "  line 4: email required -> row4",
            "  line 5: bad zip -> row5");

        Assert.AreEqual(expected, report.GetRejectionSummary());
    }

    [TestMethod]
    public void GetRejectionSummaryEqualCountsOrdersReasonsAlphabetically()
    {
        // Listed in reverse alphabetical order so the ThenBy(key) tie-break is exercised.
        var report = MakeReport(
        [
            new Rejection(2, "row2", "zebra"),
            new Rejection(3, "row3", "apple"),
            new Rejection(4, "row4", "mango"),
        ]);

        var expected = string.Join('\n',
            "Removed 3 people:",
            "  apple: 1",
            "  mango: 1",
            "  zebra: 1",
            "Details:",
            "  line 2: zebra -> row2",
            "  line 3: apple -> row3",
            "  line 4: mango -> row4");

        Assert.AreEqual(expected, report.GetRejectionSummary());
    }

    // ======================================================================
    // SaveCsvToFile
    // ======================================================================

    [TestMethod]
    public void SaveCsvToFileWritesCsvToGivenPath()
    {
        const string csv = "FirstName,LastName\nJohn,Doe";
        var report = MakeReport([], csv);
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.csv");

        try
        {
            report.SaveCsvToFile(path);

            Assert.IsTrue(File.Exists(path));
            Assert.AreEqual(csv, File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void SaveCsvToFileDefaultFileNameWritesEnrichedCsvInWorkingDirectory()
    {
        const string csv = "a,b\n1,2";
        var report = MakeReport([], csv);
        var path = Path.Combine(Environment.CurrentDirectory, "enriched.csv");

        try
        {
            report.SaveCsvToFile();

            Assert.IsTrue(File.Exists(path));
            Assert.AreEqual(csv, File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ======================================================================
    // BuildAsync
    // (the test with a failing request waits on HttpClientWrapper's retry jitter, up to ~3s)
    // Each test below has one person at most going through the zip lookup, so requests never overlap.
    // ======================================================================

    [TestMethod]
    public async Task BuildAsyncAllValidReturnsEnrichedCsvAndNoRejections()
    {
        var csv = $"{PeopleHeader}\nJohn,Doe,john@x.com,99201";
        var handler = new FakeHandler((req, _) => Task.FromResult(
            req.RequestUri!.AbsolutePath.StartsWith(ZipPrefix, StringComparison.InvariantCulture) ? Http.Ok("Spokane,WA") : Http.Ok(csv)));

        var report = await PeopleZipReport.BuildAsync(Http.Wrapper(handler), "someone", CancellationToken.None);

        var expectedRow = new EnrichedPerson(new Person(2, "John", "Doe", "john@x.com", "99201"), new("Spokane", "WA")).ToCsvRow();
        Assert.AreEqual("FirstName,LastName,EmailAddress,ZipCode,City,State\n" + expectedRow, report.CsvString);
        Assert.IsEmpty(report.Rejections);
    }

    [TestMethod]
    public async Task BuildAsyncMergesRejectionsEnrichmentFirstThenImport()
    {
        var csv = string.Join("\n",
            PeopleHeader,
            "Bad,Row",                      // line 2: import rejection
            "John,Doe,john@x.com,99201");   // line 3: zip lookup fails -> enrichment rejection
        var handler = new FakeHandler((req, _) => Task.FromResult(
            req.RequestUri!.AbsolutePath.StartsWith(ZipPrefix, StringComparison.InvariantCulture)
                ? Http.Status(HttpStatusCode.InternalServerError)
                : Http.Ok(csv)));

        var report = await PeopleZipReport.BuildAsync(Http.Wrapper(handler), "someone", CancellationToken.None);

        var john = new Person(3, "John", "Doe", "john@x.com", "99201");
        var expected = new[]
        {
            new Rejection(3, john.ToCsvRow(), Reasons.RequestFailed),    // from PeopleEnricher
            new Rejection(2, "Bad,Row", Reasons.WrongFieldCount),        // from Importer
        };
        CollectionAssert.AreEqual(expected, report.Rejections.ToArray());
    }

    [TestMethod]
    public async Task BuildAsyncImportFailsThrowsWithoutZipLookups()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Http.Status(HttpStatusCode.InternalServerError)));

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            PeopleZipReport.BuildAsync(Http.Wrapper(handler), "someone", CancellationToken.None));

        Assert.IsFalse(handler.Paths.Any(p => p.StartsWith(ZipPrefix, StringComparison.InvariantCulture)));
    }

    [TestMethod]
    public async Task BuildAsyncCancelledThrows()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok(PeopleHeader)));

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            PeopleZipReport.BuildAsync(Http.Wrapper(handler), "someone", cts.Token));
    }
}