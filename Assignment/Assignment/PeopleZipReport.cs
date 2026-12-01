namespace Assignment;

public class PeopleZipReport
{
    public required IReadOnlyList<Rejection> Rejections { get; init; }
    public required string CsvString { get; init; }

    public static async Task<PeopleZipReport> BuildAsync(HttpClientWrapper wrapper,
        string user,
        CancellationToken cancellationToken)
    {
        Importer importer = new(wrapper);
        var people = await importer.ImportPeopleAsync(user, cancellationToken);

        const int maxThreadsInFlight = 5;
        var enriched = await PeopleEnricher.EnrichPeopleAsync(people.People, 5, wrapper, cancellationToken);



        return new PeopleZipReport { CsvString = enriched.ToCsvString(), Rejections = [.. enriched.Rejections, .. people.Rejections] };
    }

    public string GetRejectionSummary()
    {
        if (Rejections.Count == 0)
        {
            return "No people were removed.";
        }

        IEnumerable<string> summary = Rejections
            .GroupBy(r => r.Reason)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key)
            .Select(g => $"  {g.Key}: {g.Count()}");

        IEnumerable<string> details = Rejections
            .OrderBy(r => r.LineNumber)
            .Select(r => $"  line {r.LineNumber}: {r.Reason} -> {r.Row}");

        IReadOnlyList<string> lines =
        [
            $"Removed {Rejections.Count} people:",
            .. summary,
            "Details:",
            .. details
        ];
        return string.Join('\n', lines);
    }

    public void SaveCsvToFile(string fileName = "enriched.csv")
    {
        File.WriteAllText(fileName, CsvString);
    }
}