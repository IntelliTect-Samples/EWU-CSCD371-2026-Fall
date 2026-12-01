namespace Assignment.Tests;

[TestClass]
public class ImporterTests
{
    [TestMethod]
    public async Task ImportPeopleAsyncThrowsOnFailure()
    {
        using var handler = new FakeHandler((_, _) =>
        {
            throw new HttpRequestException();
        });

        var wrapper = Http.FastWrapper(handler, 1);
        var importer = new Importer(wrapper);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => importer.ImportPeopleAsync("Ben", CancellationToken.None));
        Assert.IsInstanceOfType<HttpRequestException>(exception.InnerException);
    }

    [TestMethod]
    public async Task ImportPeopleAsyncReturnsParsedResultOnSuccess()
    {
        const string csv = "FirstName,LastName,EmailAddress,ZipCode\n" +
            "Jane,Doe,jane.doe@example.com,99201\n" +
            "Bad,Email,not-an-email,99201";

        using var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok(csv)));

        var wrapper = Http.FastWrapper(handler, maxAttempts: 1);
        var importer = new Importer(wrapper);

        ParseResult result = await importer.ImportPeopleAsync("Ben", CancellationToken.None);

        Assert.HasCount(1, result.People);
        Assert.AreEqual("jane.doe@example.com", result.People[0].EmailAddress);
        Assert.HasCount(1, result.Rejections);
        Assert.AreEqual(Reasons.EmailInvalidFormat, result.Rejections[0].Reason);
    }
}