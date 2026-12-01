namespace ForceConnector.Core.Models;

public sealed record Rejection 
{
    public string EmailAddress { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;

    /// <summary>
    /// Short, person-independent label used to group and count
    /// rejections, such as <see cref="RejectionCategories.InvalidPerson"/>.
    /// </summary>
    public string Category { get; init; } = string.Empty;
}
