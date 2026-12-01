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
            return new(null, Reasons.LocationInvalidFormat);
        }
        if (tokens[0] is null || tokens[0].IsWhiteSpace())
        {
            return new(null, Reasons.CityRequired);
        }
        if (tokens[1] is null || tokens[1].IsWhiteSpace())
        {
            return new(null, Reasons.StateRequired);
        }
        else if (tokens[1].Length != 2 || !tokens[1].All(char.IsLetter))
        {
            return new(null, Reasons.StateInvalidFormat);
        }

        else
        {
            return new((tokens[0], tokens[1]), null);
        }
    }
}