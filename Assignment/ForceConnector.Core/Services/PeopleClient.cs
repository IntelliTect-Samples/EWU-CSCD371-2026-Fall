using System.Net;

using ForceConnector.Core.Generated;
using ForceConnector.Core.Interfaces;

namespace ForceConnector.Core.Services;

/// <summary>
/// Downloads the people CSV from the API using the
/// NSwag-generated <see cref="IMayhemMarmotClient"/>.
/// </summary>
public sealed class PeopleClient : IPeopleClient
{
    private readonly IMayhemMarmotClient _apiClient;
    private readonly TimeSpan _requestTimeout;

    public PeopleClient(
        IMayhemMarmotClient apiClient,
        TimeSpan? requestTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(apiClient);

        _apiClient = apiClient;
        _requestTimeout = requestTimeout ?? ApiResponseReader.DefaultRequestTimeout;
    }

    public async Task<string> DownloadPeopleCsvAsync(
        string user,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(user);

        // A per-request timeout so a hung request becomes an
        // OperationCanceledException that the retry policy can retry,
        // while the caller's token still cancels everything.
        using CancellationTokenSource timeout =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);
        timeout.CancelAfter(_requestTimeout);

        try
        {
            using FileResponse response =
                await _apiClient.GetPeopleAsync(
                    user,
                    cancellationToken: timeout.Token);

            return await ApiResponseReader.ReadBodyAsync(
                response,
                timeout.Token);
        }
        catch (ApiException ex)
        {
            throw new HttpRequestException(
                $"People endpoint returned HTTP {ex.StatusCode}.",
                ex,
                (HttpStatusCode)ex.StatusCode);
        }
    }
}
