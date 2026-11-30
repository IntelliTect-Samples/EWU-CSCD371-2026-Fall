using ForceConnector.Core.Services;
using ForceConnector.Core.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
namespace ForceConnector.Tests;

[TestClass]
public class CsvWriterTester
{
    [TestMethod]
    public async Task WriteAsyncCreatesCsv()
    {
        string path = Path.GetTempFileName();

        try
        {
            await CsvWriter.WriteAsync(
                path,
                [],
                CancellationToken.None);

            Assert.IsTrue(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public async Task WriteAsyncEscapesSpecialFields()
    {
        string path = Path.Combine(
            Path.GetTempPath(),
            $"people-{Guid.NewGuid():N}.csv");

        try
        {
            await CsvWriter.WriteAsync(
                path,
                [new EnrichedPerson
                {
                    FirstName = "Mateo, Jr.",
                    LastName = "Edwards",
                    EmailAddress = "mateo@example.com",
                    ZipCode = "99201",
                    City = "Spokane",
                    State = "WA"
                }],
                CancellationToken.None);

            string[] lines = await File.ReadAllLinesAsync(path);

            Assert.AreEqual(
                "\"Mateo, Jr.\",Edwards,mateo@example.com,99201,Spokane,WA",
                lines[1]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public async Task WriteAsyncWritesHeaderAndOneLinePerPerson()
    {
        string directory = CreateTempDirectory();
        string path = Path.Combine(directory, "people.csv");

        try
        {
            await CsvWriter.WriteAsync(
                path,
                [
                    new EnrichedPerson
                    {
                        FirstName = "Mateo",
                        LastName = "Edwards",
                        EmailAddress = "mateo@example.com",
                        ZipCode = "99201",
                        City = "SPOKANE",
                        State = "WA"
                    }
                ],
                CancellationToken.None);

            string[] lines = await File.ReadAllLinesAsync(path);

            Assert.HasCount(2, lines);
            Assert.AreEqual(
                "FirstName,LastName,EmailAddress,ZipCode,City,State",
                lines[0]);
            Assert.AreEqual(
                "Mateo,Edwards,mateo@example.com,99201,SPOKANE,WA",
                lines[1]);
            Assert.HasCount(1, Directory.GetFiles(directory));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [TestMethod]
    public async Task WriteAsyncLeavesNoFilesWhenCanceled()
    {
        string directory = CreateTempDirectory();
        using CancellationTokenSource cancellation = new();
        await cancellation.CancelAsync();

        try
        {
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => CsvWriter.WriteAsync(
                    Path.Combine(directory, "people.csv"),
                    [],
                    cancellation.Token));

            Assert.IsEmpty(Directory.GetFiles(directory));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [TestMethod]
    public async Task WriteAsyncLeavesNoFilesWhenPeopleCannotBeRead()
    {
        string directory = CreateTempDirectory();

        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => CsvWriter.WriteAsync(
                    Path.Combine(directory, "people.csv"),
                    FailingPeople(),
                    CancellationToken.None));

            Assert.IsEmpty(Directory.GetFiles(directory));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [TestMethod]
    public async Task WriteAsyncKeepsExistingFileWhenCanceled()
    {
        string directory = CreateTempDirectory();
        string path = Path.Combine(directory, "people.csv");
        await File.WriteAllTextAsync(path, "previous run");
        using CancellationTokenSource cancellation = new();
        await cancellation.CancelAsync();

        try
        {
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => CsvWriter.WriteAsync(
                    path,
                    [],
                    cancellation.Token));

            Assert.AreEqual("previous run", await File.ReadAllTextAsync(path));
            Assert.HasCount(1, Directory.GetFiles(directory));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static string CreateTempDirectory()
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            $"force-connector-{Guid.NewGuid():N}");

        Directory.CreateDirectory(directory);

        return directory;
    }

    private static IEnumerable<EnrichedPerson> FailingPeople()
    {
        yield return new EnrichedPerson
        {
            FirstName = "Mateo",
            LastName = "Edwards",
            EmailAddress = "mateo@example.com",
            ZipCode = "99201",
            City = "SPOKANE",
            State = "WA"
        };

        throw new InvalidOperationException("Source failed mid-write.");
    }
}
