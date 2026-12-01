using System.Net;

using ForceConnector.Core.Interfaces;
using ForceConnector.Core.Models;

namespace ForceConnector.Core.Services;

public sealed class PeopleEnricher : IPeopleEnricher
{
    private readonly IPeopleClient _peopleClient;
    private readonly ILocationClient _locationClient;
    private readonly PersonValidator _personValidator;
    private readonly LocationValidator _locationValidator;
    private readonly ICsvParser _csvParser;
    private const int MaxConcurrentLookups = 10;

    /// <summary>
    /// The people endpoint's "InvalidData" mode returns a well-formed
    /// CSV with random ZIP codes swapped in, which cannot be detected
    /// from a single download. A healthy download is always identical
    /// while the corrupted ones are random, so the CSV is only trusted
    /// once the same content has been downloaded twice.
    /// </summary>
    private const int MaxPeopleDownloads = 10;

    public PeopleEnricher(
    IPeopleClient peopleClient,
    ILocationClient locationClient,
    ICsvParser csvParser)
    {
        _peopleClient = peopleClient;
        _locationClient = locationClient;

        _personValidator = new PersonValidator();
        _locationValidator = new LocationValidator();
        _csvParser = csvParser;
    }

    public async Task<EnrichmentResult> EnrichAsync(
        string user,
        CancellationToken cancellationToken)
    {
        string csv =
            await DownloadVerifiedPeopleCsvAsync(
                user,
                cancellationToken);

        CsvParseResult parseResult =
            _csvParser.ParsePeopleWithRejections(csv);

        var validatedPeople =
            parseResult.People
                .Select(person => new
                {
                    Person = person,
                    Errors = _personValidator.GetErrors(person)
                })
                .ToList();

        List<Person> validPeople =
            validatedPeople
                .Where(validated => validated.Errors.Count == 0)
                .Select(validated => validated.Person)
                .ToList();

        List<Rejection> rejections =
        [
            .. parseResult.Rejections,
            .. validatedPeople
                .Where(validated => validated.Errors.Count > 0)
                .Select(validated => new Rejection
                {
                    Category = RejectionCategories.InvalidPerson,
                    EmailAddress = validated.Person.EmailAddress,
                    Reason = string.Join(" ", validated.Errors)
                })
        ];

        using SemaphoreSlim semaphore =
            new(MaxConcurrentLookups);

        // Start the lookups outside of LINQ so the HTTP calls
        // (side effects) stay out of the queries.
        List<Task<Location?>> lookups = [];

        foreach (Person person in validPeople)
        {
            lookups.Add(
                LookupLocationAsync(
                    person,
                    semaphore,
                    rejections,
                    cancellationToken));
        }

        Location?[] locations =
            await Task.WhenAll(lookups);

        List<EnrichedPerson> enrichedPeople =
            validPeople
                .Zip(locations)
                .Where(pair => pair.Second is not null)
                .Select(pair => new EnrichedPerson
                {
                    FirstName = pair.First.FirstName,
                    LastName = pair.First.LastName,
                    EmailAddress = pair.First.EmailAddress,
                    ZipCode = pair.First.ZipCode,
                    City = pair.Second!.City,
                    State = pair.Second.State
                })
                .ToList();

        return new EnrichmentResult
        {
            People = enrichedPeople,
            Rejections = rejections
        };
    }

    private async Task<string> DownloadVerifiedPeopleCsvAsync(
        string user,
        CancellationToken cancellationToken)
    {
        // Failures that survive the retry policy propagate, so a run
        // that cannot get the people CSV fails instead of producing
        // a partial or empty file.
        HashSet<string> seen = new(StringComparer.Ordinal);

        for (int download = 1;
            download <= MaxPeopleDownloads;
            download++)
        {
            string csv =
                await RetryPolicy.ExecuteAsync(
                    () => _peopleClient.DownloadPeopleCsvAsync(
                        user,
                        cancellationToken),
                    cancellationToken);

            // Any repeat counts, not just back-to-back ones, so a
            // corrupted download in between does not reset the check.
            if (!seen.Add(csv))
            {
                return csv;
            }
        }

        throw new InvalidDataException(
            $"No two of {MaxPeopleDownloads} downloads of the people CSV " +
            "matched, so it could not be verified.");
    }

    private async Task<Location?> LookupLocationAsync(
        Person person,
        SemaphoreSlim semaphore,
        List<Rejection> rejections,
        CancellationToken cancellationToken)
    {
        await semaphore.WaitAsync(
            cancellationToken);

        try
        {
            Location location =
                await RetryPolicy.ExecuteAsync(
                    () =>
                        _locationClient.LookupAsync(
                            person.ZipCode,
                            cancellationToken),
                    cancellationToken);

            IReadOnlyList<string> errors =
                _locationValidator.GetErrors(location);

            if (errors.Count > 0)
            {
                AddRejection(
                    rejections,
                    person,
                    RejectionCategories.InvalidLocation,
                    string.Join(" ", errors));

                return null;
            }

            return location;
        }
        catch (HttpRequestException ex)
            when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            AddRejection(
                rejections,
                person,
                RejectionCategories.ZipNotFound,
                $"ZIP code {person.ZipCode} was not found.");

            return null;
        }
        catch (HttpRequestException ex)
        {
            AddRejection(
                rejections,
                person,
                RejectionCategories.LookupFailed,
                $"ZIP lookup failed for ZIP " +
                $"{person.ZipCode}: {ex.Message}");

            return null;
        }
        catch (OperationCanceledException)
            when (!cancellationToken.IsCancellationRequested)
        {
            AddRejection(
                rejections,
                person,
                RejectionCategories.LookupTimedOut,
                $"ZIP lookup timed out for ZIP " +
                $"{person.ZipCode}");

            return null;
        }
        catch (InvalidDataException ex)
        {
            AddRejection(
                rejections,
                person,
                RejectionCategories.InvalidLocation,
                $"Location service returned invalid data " +
                $"for ZIP {person.ZipCode}: " +
                $"{ex.Message}");

            return null;
        }
        finally
        {
            semaphore.Release();
        }
    }

    private static void AddRejection(
        List<Rejection> rejections,
        Person person,
        string category,
        string reason)
    {
        lock (rejections)
        {
            rejections.Add(
                new Rejection
                {
                    Category = category,
                    EmailAddress = person.EmailAddress,
                    Reason = reason
                });
        }
    }
}
