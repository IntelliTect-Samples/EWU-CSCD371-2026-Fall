using System.Text.RegularExpressions;

using ForceConnector.Core.Interfaces;
using ForceConnector.Core.Models;

namespace ForceConnector.Core.Services;

public sealed class PersonValidator : IValidator<Person>
{
    private static readonly Regex EmailPattern =
        new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

    public bool IsValid(Person value)
    {
        return GetErrors(value).Count == 0;
    }

    public IReadOnlyList<string> GetErrors(Person value)
    {
        List<string> errors = [];

        if (string.IsNullOrWhiteSpace(value.FirstName))
        {
            errors.Add("First name is required.");
        }

        if (string.IsNullOrWhiteSpace(value.LastName))
        {
            errors.Add("Last name is required.");
        }

        if (string.IsNullOrWhiteSpace(value.EmailAddress))
        {
            errors.Add("Email address is required.");
        }
        else if (!EmailPattern.IsMatch(value.EmailAddress))
        {
            errors.Add("Email address is invalid.");
        }

        if (string.IsNullOrWhiteSpace(value.ZipCode))
        {
            errors.Add("ZIP code is required.");
        }
        else if (!Regex.IsMatch(value.ZipCode, @"^\d{5}$"))
        {
            errors.Add("ZIP code must be 5 digits.");
        }

        return errors;
    }
}
