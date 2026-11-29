namespace Assignment;

public class PeopleEnricher
{
    private static (EnrichedPerson?, Rejection?) Enrich(Person person, DownloadResult downloadResult)
    {
        if (!downloadResult.IsSuccess)
        {
            return (null, new Rejection(person.LineNumber, person.ToCsvRow(), downloadResult.FailReason ?? Reasons.RequestFailed));
        }

        var parseResult = LocationParser.ParseLocation(downloadResult.Csv!); //this can't be null

        if (parseResult.Place is var (city, state))
        {
            EnrichedPerson enriched = new(person, new(city, state));
            return (enriched, null);
        }
        else if (parseResult.Error is not null)
        {
            Rejection rejection = new(person.LineNumber, person.ToString(), parseResult.Error);
            return (null, rejection);
        }
        else
        {
            Rejection rejection = new(person.LineNumber, person.ToString(), "failed to parse");
            return (null, rejection);
        }
    }

    private static async Task<(Person, DownloadResult)> DownloadCityState(Person person, SemaphoreSlim limiter, HttpClientWrapper wrapper, CancellationToken cancellationToken)
    {
        await limiter.WaitAsync(cancellationToken);
        try
        {
            DownloadResult result = await wrapper.DownloadZipAsync(person.ZipCode, cancellationToken);
            return (person, result);
        }
        finally
        {
            limiter.Release();
        }
    }

    private static async Task<EnrichmentResult> EnrichPeopleAsync(
        IEnumerable<Person> people,
        SemaphoreSlim limiter,
        HttpClientWrapper wrapper,
        CancellationToken cancellationToken)
    {
        List<Task<(Person Person, DownloadResult Download)>> tasks = [];

        foreach (Person person in people)
        {
            tasks.Add(DownloadCityState(person, limiter, wrapper, cancellationToken));
        }

        var results = await Task.WhenAll(tasks);

        var enrichedResults = results.Select(result => Enrich(result.Person, result.Download)).ToList();
        var enrichedPeople = enrichedResults.Select(enriched => enriched.Item1).OfType<EnrichedPerson>().ToList();
        var rejected = enrichedResults.Select(enriched => enriched.Item2).OfType<Rejection>().ToList();

        return new(enrichedPeople, rejected);
    }

    public static async Task<(string? csv, IReadOnlyList<Rejection>? rejections)> BuildEnrichedCsvAsync(
        IEnumerable<Person> people,
        int MaxActiveThreads,
        HttpClientWrapper wrapper,
        CancellationToken cancellationToken)
    {
        using var limiter = new SemaphoreSlim(initialCount: MaxActiveThreads);

        var enriched = await EnrichPeopleAsync(people, limiter, wrapper, cancellationToken);

        if (enriched is null) return (null, null); // causes to throw?

        var csvs = enriched.EnrichedPeople.Select(p => p.ToCsvRow()).ToList();
        string csv = string.Join('\n', csvs);

        return ("FirstName,LastName,EmailAddress,ZipCode,City,State" + "\n" + csv, enriched.Rejections);
    }

}