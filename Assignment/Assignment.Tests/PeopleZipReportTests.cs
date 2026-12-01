namespace Assignment.Tests;

[TestClass]
public class PeopleZipReportTests()
{
    [TestMethod]
    public void SaveCsvToFileWritesCsvString()
    {
        var report = new PeopleZipReport
        {
            CsvString = "FirstName,LastName,EmailAddress,ZipCode,City,State\nJane,Doe,jane@example.com,99201,Spokane,WA",
            Rejections = []
        };

        string tempFile = Path.Combine(Path.GetTempPath(), $"enriched-{Guid.NewGuid()}.csv");
        try
        {
            report.SaveCsvToFile(tempFile);
            Assert.IsTrue(File.Exists(tempFile));
            Assert.AreEqual(report.CsvString, File.ReadAllText(tempFile));
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [TestMethod]
    public void GetRejectionSummaryHandlesEmptyAndFilledRejections()
    {
        var empty = new PeopleZipReport { CsvString = "", Rejections = [] };
        Assert.AreEqual("No people were removed.", empty.GetRejectionSummary());

        var report = new PeopleZipReport
        {
            CsvString = "",
            Rejections =
            [
                new Rejection(5, "row5", Reasons.ZipInvalidFormat),
            new Rejection(2, "row2", Reasons.EmailInvalidFormat),
            new Rejection(8, "row8", Reasons.ZipInvalidFormat)
            ]
        };

        string text = report.GetRejectionSummary();

        Assert.Contains("Removed 3 people:", text);
        Assert.Contains($"  {Reasons.ZipInvalidFormat}: 2", text);
        Assert.Contains($"  {Reasons.EmailInvalidFormat}: 1", text);
        Assert.IsLessThan(text.IndexOf("line 5:", StringComparison.Ordinal),
            text.IndexOf("line 2:", StringComparison.Ordinal));

        Assert.IsLessThan(text.IndexOf("line 8:", StringComparison.Ordinal),
            text.IndexOf("line 5:", StringComparison.Ordinal));
    }
}
