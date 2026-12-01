namespace ForceConnector.Core.Models;

public sealed record EnrichmentResult
{
    public IReadOnlyList<EnrichedPerson> People { get; init; }
    = [];
    public IReadOnlyList<Rejection> Rejections { get; init; }
    = [];

    /// <summary>
    /// Counts the rejections in each category, largest first.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, int>> CountRejectionsByCategory()
    {
        return Rejections
            .GroupBy(rejection => rejection.Category)
            .Select(group => KeyValuePair.Create(group.Key, group.Count()))
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .ToList();
    }
}
