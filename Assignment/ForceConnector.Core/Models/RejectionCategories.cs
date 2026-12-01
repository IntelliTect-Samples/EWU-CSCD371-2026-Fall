namespace ForceConnector.Core.Models;

/// <summary>
/// The categories used to group rejected people.
/// </summary>
public static class RejectionCategories
{
    public const string MalformedRow = "Malformed CSV row";
    public const string InvalidPerson = "Invalid person data";
    public const string ZipNotFound = "ZIP code not found";
    public const string InvalidLocation = "Invalid location data";
    public const string LookupFailed = "Location lookup failed";
    public const string LookupTimedOut = "Location lookup timed out";
}
