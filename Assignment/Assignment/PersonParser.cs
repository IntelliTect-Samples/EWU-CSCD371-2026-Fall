using System.Text.RegularExpressions;

namespace Assignment;

public static partial class PersonParser
{
    [GeneratedRegex(@"^[^@]+@[^@]+\.[^@]+$")]
    private static partial Regex ValidEmail();


    private static string[] SplitFields(string line)
    {
        return line.Split(',', StringSplitOptions.TrimEntries);
    }

    private static string? ValidateFields(string[] fields)
    {
        if (fields.Length != 4)
        {
            return Reasons.WrongFieldCount;
        }

        if (string.IsNullOrWhiteSpace(fields[0]))
        {
            return Reasons.FirstNameRequired;
        }

        if (string.IsNullOrWhiteSpace(fields[1]))
        {
            return Reasons.LastNameRequired;
        }

        if (string.IsNullOrWhiteSpace(fields[2]))
        {
            return Reasons.EmailRequired;
        }

        if (!ValidEmail().IsMatch(fields[2]))
        {
            return Reasons.EmailInvalidFormat;
        }

        if (string.IsNullOrWhiteSpace(fields[3]))
        {
            return Reasons.ZipRequired;
        }

        if (fields[3].Length != 5 || !fields[3].All(char.IsAsciiDigit))
        {
            return Reasons.ZipInvalidFormat;
        }

        return null;
    }
    private static Person CreatePerson(int lineNumber, string[] fields)
    {
        return new Person(lineNumber, fields[0], fields[1], fields[2], fields[3]);
    }

    /// <summary>
    /// Rarses a csv string into a valid <see cref="Person"/> object.
    /// skips header row and blank lines
    /// invalid rows are added to <see cref="ParseResult.Rejections"/> rather than thrown
    /// Rules:
    /// - Must contain 4 comma separated fields (first, lastname, email, zip) per row
    /// - All fields must not be empty or whitespace
    /// - email must have exactly 1 @ symbol folowed by at least one . 
    ///     example: email@website.com
    /// - zipcode must be 5 ASCII digits
    /// </summary>
    /// <param name="csv">csv string starting with a header row</param>
    /// <returns><see cref="ParseResult"/> containing parsed people and rejections</returns>
    public static ParseResult ParseCsv(string csv)
    {
        var rows = csv
            .Split('\n', StringSplitOptions.TrimEntries)
            .Select((line, index) => (Line: line, LineNumber: index + 1))
            .Skip(1)
            .Where(r => !string.IsNullOrWhiteSpace(r.Line))
            .Select(r =>
            {
                string[] fields = SplitFields(r.Line);
                return (r.Line, r.LineNumber, Fields: fields, Errors: ValidateFields(fields));
            })
            .ToList();

        var people = rows.Where(row => row.Errors is null).Select(row => CreatePerson(row.LineNumber, row.Fields)).ToList();
        var rejections = rows.Where(row => row.Errors is not null).Select(row => new Rejection(row.LineNumber, row.Line, row.Errors!)).ToList();

        return new ParseResult(people, rejections);
    }


}
