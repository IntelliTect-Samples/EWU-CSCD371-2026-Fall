using ForceConnector.Core.Generated;
using ForceConnector.Core.Interfaces;
using ForceConnector.Core.Models;
using ForceConnector.Core.Services;

using CancellationTokenSource cts = new();

// Ctrl+C cancels the run cleanly instead of killing the process.
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

// One HttpClient, reused for every request. The per-request timeouts
// live in the clients, so the HttpClient's own timeout is only a backstop.
using HttpClient httpClient = new()
{
    BaseAddress =
        new Uri(
            "https://mayhem-marmot-api.livelystone-63fe914c.westus.azurecontainerapps.io")
};

// The NSwag-generated wrapper is the only thing that talks to the API.
IMayhemMarmotClient apiClient =
    new MayhemMarmotClient(httpClient);

IPeopleClient peopleClient =
    new PeopleClient(apiClient);

ILocationClient locationClient =
    new LocationClient(apiClient);

ICsvParser csvParser =
    new CsvParser();

PeopleEnricher enricher =
    new PeopleEnricher(
        peopleClient,
        locationClient,
        csvParser);

try
{
    EnrichmentResult result =
        await enricher.EnrichAsync(
            "Mateo",
            cts.Token);

    await CsvWriter.WriteAsync(
        "people.csv",
        result.People,
        cts.Token);

    Console.WriteLine(
        $"Enriched {result.People.Count} people.");

    Console.WriteLine(
        $"Rejected {result.Rejections.Count} people.");

    foreach (KeyValuePair<string, int> category in
        result.CountRejectionsByCategory())
    {
        Console.WriteLine(
            $"  {category.Key}: {category.Value}");
    }

    foreach (Rejection rejection in result.Rejections)
    {
        Console.WriteLine(
            $"Rejected {rejection.EmailAddress}: " +
            rejection.Reason);
    }
}
catch (OperationCanceledException)
    when (cts.IsCancellationRequested)
{
    Console.Error.WriteLine("Run canceled.");
    Environment.ExitCode = 1;
}
catch (Exception ex)
{
    Console.Error.WriteLine(
        $"Run failed: {ex}");
    Environment.ExitCode = 1;
}
