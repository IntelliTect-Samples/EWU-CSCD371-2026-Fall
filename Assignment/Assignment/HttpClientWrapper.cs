namespace Assignment;

public sealed class HttpClientWrapper(IHttpClientFactory httpClientFactory)
{
    private static readonly Random _jitterer = new();
    public const string ClientName = "MayhemMarmotApi";

    // GET /people/{user} -> CSV of 100 people
    public Task<DownloadResult> DownloadPeopleCsvAsync(string user, CancellationToken cancellationToken = default)
        => GetAsync($"/people/{Uri.EscapeDataString(user)}", cancellationToken);

    // GET /people/zip/{zip} -> one line like "Spokane","WA"
    public Task<DownloadResult> DownloadZipAsync(string zip, CancellationToken cancellationToken = default)
        => GetAsync($"/people/zip/{Uri.EscapeDataString(zip)}", cancellationToken);

    private async Task<DownloadResult> GetAsync(string path, CancellationToken cancellationToken)
    {
        DownloadResult lastFailure = DownloadResult.Fail(Reasons.RequestFailed, null);
        var attemptTimeout = TimeSpan.FromSeconds(5);

        var client = httpClientFactory.CreateClient(ClientName);

        const int maxAttempts = 4;
        for (int attempt = 1; attempt <= maxAttempts; attempt++) //retries 4 times
        {
            if (attempt > 1)
            {
                //var delay = TimeSpan.FromSeconds(Math.Pow(2, attempt - 1))
                //    + TimeSpan.FromMilliseconds(Random.Shared.Next(0, 1000)); // backoff with some jitter
                var delay = TimeSpan.FromMilliseconds(Random.Shared.Next(0, 1000));
                await Task.Delay(delay, cancellationToken);
            }

            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attemptCts.CancelAfter(attemptTimeout);

            try
            {
                string body = await client.GetStringAsync(path, attemptCts.Token);

                if (!string.IsNullOrWhiteSpace(body))
                {
                    return DownloadResult.Success(body);
                }

                lastFailure = DownloadResult.Fail(Reasons.EmptyResponse, null);
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                lastFailure = DownloadResult.Fail(Reasons.TimedOut, ex);
            }
            catch (HttpRequestException ex)
            {
                lastFailure = DownloadResult.Fail(Reasons.RequestFailed, ex);
            }
        }

        return lastFailure;
    }
}