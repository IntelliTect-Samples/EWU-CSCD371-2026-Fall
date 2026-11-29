namespace Assignment;

public record LocationParseResult((string, string)? Place, string? Error);

public static class LocationParser
{
    public static LocationParseResult ParseLocation(string csv)
    {
        ArgumentNullException.ThrowIfNull(csv);


        var tokens = csv.Split(',').Select(t => t.Trim('"')).ToArray();
        if (tokens.Length != 2)
        {
            return new(null, "requires 2 tokens");
        }
        if (tokens[0] is null || tokens[0].IsWhiteSpace())
        {
            return new(null, "city is missing");
        }
        if (tokens[1] is null || tokens[1].IsWhiteSpace())
        {
            return new(null, "state is missing");
        }
        else if (tokens[1].Length != 2)
        {
            return new(null, $"invalid state (should be only 2 characters)");
        }

        else
        {
            return new((tokens[0], tokens[1]), null);
        }
    }
}