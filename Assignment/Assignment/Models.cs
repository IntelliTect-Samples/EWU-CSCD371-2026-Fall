namespace Assignment;

public sealed record Person(
    int LineNumber,
    string FirstName,
    string LastName,
    string EmailAddress,
    string ZipCode)
{
    public string ToCsvRow() => $"{FirstName},{LastName},{EmailAddress},{ZipCode}";
}

public sealed record Place(string City, string State);

public sealed record EnrichedPerson(Person Person, Place Place)
{
    public string ToCsvRow() => $"{Person.ToCsvRow()},{Place.City},{Place.State}";
}

public sealed record Rejection(int LineNumber, string Row, string Reason);

public sealed record ParseResult(
    IReadOnlyList<Person> People,
    IReadOnlyList<Rejection> Rejections);

public sealed record EnrichmentResult(
    IReadOnlyList<EnrichedPerson> EnrichedPeople,
    IReadOnlyList<Rejection> Rejections)
{
    public string ToCsvString()
    {
        string header = "FirstName,LastName,EmailAddress,ZipCode,City,State";
        var rows = EnrichedPeople.Select(e => e.ToCsvRow()).ToList();
        return header + "\n" + string.Join('\n', rows);
    }
}

/// <summary>
/// Rejection reasons, defined here for easier grouping
/// </summary>
public static class Reasons
{
    public const string WrongFieldCount = "4 fields expected";
    public const string FirstNameRequired = "The first name is required";
    public const string LastNameRequired = "The last name is required";
    public const string EmailRequired = "The email is required";
    public const string EmailInvalidFormat = "The email must have a valid format";
    public const string ZipRequired = "The zip code is required";
    public const string ZipInvalidFormat = "The zip code must be 5 digits";


    public const string LocationInvalidFormat = "Location must contain exactly two comma-separated values.";
    public const string CityRequired = "City is required.";
    public const string StateRequired = "State is required.";
    public const string StateInvalidFormat = "State must be a 2-letter code.";


    public const string EmptyResponse = "Empty response";
    public const string TimedOut = "Timed out";
    public const string RequestFailed = "HTTP request failed";
    public const string ZipLookupInvalidData = "ZIP lookup returned invalid data";
}