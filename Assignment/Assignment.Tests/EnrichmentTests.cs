using System.Net;

namespace Assignment.Tests;

[TestClass]
public class EnrichmentTests
{
    private readonly IReadOnlyList<Person> _people = [
            new Person(2, "Daija", "Ortiz", "Shayne20@hotmail.com", "99212"),
            new Person(3,"Leonel","Stehr","Mathew.Mayer70@yahoo.com","97457"),
            new Person(4,"Mortimer","Pouros","Meghan93@hotmail.com","77960"),
            new Person(5,"Zack","Graham","Elva.Marks@yahoo.com","09855"),
            new Person(6,"Burley","Bartoletti","Giovanni28@gmail.com","62082"),
            new Person(7,"Paige","Hodkiewicz","Woodrow.Christiansen37@gmail.com","65541"),
            new Person(8,"Vilma","Reichert","Rudy77@hotmail.com","94596"),
            new Person(9,"Kari","Walter","Jayme56@gmail.com","27243")
        ];

    [TestMethod]
    public async Task EnrichPeopleAsyncHasFiveThreadsInFlightMax()
    {
        int inFlight = 0;
        int maxInFlight = 0;
        Lock gateLock = new();
        using var gate = new SemaphoreSlim(0);
        using var fiveActive = new SemaphoreSlim(0, 1);

        using var handler = new FakeHandler(async (_, _) =>
        {
            lock (gateLock)
            {
                inFlight++;
                if (inFlight > maxInFlight)
                    maxInFlight = inFlight;

                if (inFlight == 5 && fiveActive.CurrentCount == 0)
                    fiveActive.Release();
            }

            try
            {
                await gate.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
                return Http.Ok("\"Spokane\",\"WA\"");
            }
            finally
            {
                lock (gateLock)
                {
                    inFlight--;
                }
            }
        });

        var task = PeopleEnricher.EnrichPeopleAsync(_people, 5, Http.Wrapper(handler), CancellationToken.None);

        await fiveActive.WaitAsync(TimeSpan.FromSeconds(5));
        gate.Release(_people.Count);

        var result = await task;

        Assert.AreEqual(5, maxInFlight);
        Assert.AreEqual(0, inFlight);
        Assert.AreEqual(_people.Count, result.EnrichedPeople.Count);
    }

    [TestMethod]
    public async Task EnrichPeopleAsyncRejectsBadInputs()
    {
        using var handler = new FakeHandler((request, _) =>
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/77960", StringComparison.Ordinal))
            {
                return Task.FromResult(Http.Ok("NotAValidLocation"));
            }

            else if (path.EndsWith("/09855", StringComparison.Ordinal))
            {
                return Task.FromResult(Http.Status(HttpStatusCode.InternalServerError));
            }

            else return Task.FromResult(Http.Ok("\"SPOKANE\",\"WA\""));
        });

        HttpClientWrapper wrapper = Http.FastWrapper(handler, maxAttempts: 2);
        var result = await PeopleEnricher.EnrichPeopleAsync(_people, maxInFlight: 3, wrapper, CancellationToken.None);

        Assert.HasCount(6, result.EnrichedPeople);
        Assert.HasCount(2, result.Rejections);

        Assert.Contains(p => p.Person.EmailAddress == "Shayne20@hotmail.com" && p.Place.City == "SPOKANE", result.EnrichedPeople);
        Assert.Contains(p => p.Person.EmailAddress == "Jayme56@gmail.com" && p.Place.City == "SPOKANE", result.EnrichedPeople);

        Assert.Contains(r => r.LineNumber == 4, result.Rejections);
        Assert.Contains(r => r.LineNumber == 5, result.Rejections);
    }
}