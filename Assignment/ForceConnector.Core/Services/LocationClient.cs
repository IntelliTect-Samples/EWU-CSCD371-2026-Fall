using System.Net;

using ForceConnector.Core.Generated;
using ForceConnector.Core.Interfaces;
using ForceConnector.Core.Models;

namespace ForceConnector.Core.Services;
/// <summary>
/// Retrieves city and state information using the
/// NSwag-generated <see cref="IMayhemMarmotClient"/>.
/// </summary>
public sealed class LocationClient : ILocationClient
{
    private readonly IMayhemMarmotClient _apiClient;
    private readonly TimeSpan _requestTimeout;

    public LocationClient(
        IMayhemMarmotClient apiClient,
        TimeSpan? requestTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(apiClient);

        _apiClient = apiClient;
        _requestTimeout = requestTimeout ?? ApiResponseReader.DefaultRequestTimeout;
    }

    public async Task<Location> LookupAsync(
        string zipCode,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipCode);

        string csv;

        // A per-request timeout so a hung request becomes an
        // OperationCanceledException that the retry policy can retry,
        // while the caller's token still cancels everything.
        using (CancellationTokenSource timeout =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken))
        {
            timeout.CancelAfter(_requestTimeout);

            try
            {
                using FileResponse response =
                    await _apiClient.GetZipAsync(
                        zipCode,
                        cancellationToken: timeout.Token);

                csv = await ApiResponseReader.ReadBodyAsync(
                    response,
                    timeout.Token);
            }
            catch (ApiException ex)
            {
                throw new HttpRequestException(
                    $"Location endpoint returned HTTP {ex.StatusCode}.",
                    ex,
                    (HttpStatusCode)ex.StatusCode);
            }
        }

        IReadOnlyList<IReadOnlyList<string>> records =
            CsvRecordParser.Parse(csv);

        if (records.Count != 1 || records[0].Count != 2)
        {
            throw new InvalidDataException(
                "Location endpoint returned invalid data.");
        }

        return new Location
        {
            City = records[0][0].Trim(),
            State = records[0][1].Trim()
        };
    }
}
