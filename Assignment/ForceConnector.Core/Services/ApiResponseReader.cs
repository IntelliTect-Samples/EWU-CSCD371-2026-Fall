using ForceConnector.Core.Generated;

namespace ForceConnector.Core.Services;

/// <summary>
/// Shared helpers for reading responses from the generated API client.
/// </summary>
internal static class ApiResponseReader
{
    /// <summary>
    /// Healthy responses arrive in well under a second, while the
    /// endpoint's "Timeout" mode stalls for about 30 seconds, so a
    /// request that takes longer than this is abandoned and retried.
    /// </summary>
    public static readonly TimeSpan DefaultRequestTimeout =
        TimeSpan.FromSeconds(5);

    public static async Task<string> ReadBodyAsync(
        FileResponse response,
        CancellationToken cancellationToken)
    {
        using StreamReader reader = new(response.Stream);

        try
        {
            return await reader.ReadToEndAsync(cancellationToken);
        }
        catch (IOException ex)
        {
            // The endpoints' "Exception" mode can send a success status and
            // then drop the connection mid-body (HttpIOException). That is a
            // transport failure like any other, so report it as one and let
            // the retry policy try again.
            throw new HttpRequestException(
                "The response ended before it was complete.",
                ex);
        }
    }
}
