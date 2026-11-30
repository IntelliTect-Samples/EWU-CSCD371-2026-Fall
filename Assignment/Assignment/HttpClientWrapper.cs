namespace Assignment;

public sealed class HttpClientWrapper(IHttpClientFactory httpClientFactory)
{
    private static readonly Random _jitterer = new();
    public const string ClientName = "MayhemMarmotApi";

    // GET /people/{user} -> CSV of 100 people
    public Task<DownloadResult> DownloadPeopleCsvAsync(string user, CancellationToken cancellationToken = default)
        => GetAsync($"/people/{Uri.EscapeDataString(user)}?code=InvalidData", cancellationToken);

    // GET /people/zip/{zip} -> one line like "Spokane","WA"
    public Task<DownloadResult> DownloadZipAsync(string zip, CancellationToken cancellationToken = default)
        => GetAsync($"/people/zip/{Uri.EscapeDataString(zip)}?code=InvalidData", cancellationToken);

    private async Task<DownloadResult> GetAsync(string path, CancellationToken cancellationToken)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        DownloadResult lastFailure = DownloadResult.Fail(Reasons.RequestFailed, null);

        linkedCts.CancelAfter(TimeSpan.FromSeconds(8)); // timeout
        var client = httpClientFactory.CreateClient(ClientName);
        //string body = await client.GetStringAsync(path, linkedCts.Token);
        const int maxAttempts = 4;
        for (int attempt = 1; ; attempt++)
        {
            if (attempt > 1)
            {
                var delay = TimeSpan.FromSeconds(Math.Pow(2, attempt)) + TimeSpan.FromMilliseconds(_jitterer.Next(0, 1000));
                await Task.Delay(delay, cancellationToken);
            }

            try
            {
                string body = await client.GetStringAsync(path);
                Console.WriteLine(body);

                if (string.IsNullOrEmpty(body) && attempt < maxAttempts)
                {
                    continue; //retry if the data is missing or null
                }

                else if (string.IsNullOrEmpty(body))
                {
                    return DownloadResult.Fail(Reasons.EmptyResponse, null);
                }

                Console.WriteLine($"attempts: {attempt}");
                return DownloadResult.Success(body);
            }
            catch (HttpRequestException) when (attempt < maxAttempts)
            {
                continue;
            }
            catch (HttpRequestException ex)
            {
                Console.WriteLine($"attempts: {attempt}");
                return DownloadResult.Fail(Reasons.RequestFailed, ex);

                //throw;
                //return DownloadResult.Fail(Reasons.RequestFailed, ex);
            }
        }

        //return DownloadResult.Success(body);
        //for (int attempt = 1; ; attempt++)
        //{
        //    try
        //    {
        //        string body = await client.GetStringAsync(path, linkedCts.Token);

        //        if (string.IsNullOrWhiteSpace(body))
        //        {
        //            return DownloadResult.Fail(Reasons.EmptyResponse, null);
        //        }

        //        else
        //        {
        //            return DownloadResult.Success(body);
        //        }

        //    }

        //    catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested) // timeout
        //    {
        //        return DownloadResult.Fail(Reasons.TimedOut, ex);
        //    }
        //    catch (HttpRequestException) when (attempt < maxAttempts) // waits for an exponentially growing amount of time with jitter, then retries
        //    {
        //        var delay = TimeSpan.FromSeconds(Math.Pow(2, attempt)) + TimeSpan.FromMilliseconds(_jitterer.Next(0, 1000));
        //        await Task.Delay(delay, cancellationToken);
        //    }
        //    catch (HttpRequestException ex)
        //    {
        //        return DownloadResult.Fail(Reasons.RequestFailed, ex);
        //    }
        //}
    }
}