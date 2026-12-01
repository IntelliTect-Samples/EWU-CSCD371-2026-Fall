using System.Net;

namespace Assignment.Tests;

[TestClass]
public class HttpClientWrapperTests
{
    // ---------- Success ----------

    [TestMethod]
    public async Task DownloadCsvAsyncSuccessReturnsCsvAndCallsPeoplePath()
    {
        using var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok("a,b\n1,2")));

        DownloadResult result = await Http.Wrapper(handler).DownloadPeopleCsvAsync("Ben");

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual("a,b\n1,2", result.Csv);
        Assert.AreEqual("/people/Ben", handler.Paths.Single());
    }

    [TestMethod]
    public async Task DownloadZipAsyncSuccessReturnsBodyAndCallsZipPath()
    {
        using var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok("\"Spokane\",\"WA\"")));

        DownloadResult result = await Http.Wrapper(handler).DownloadZipAsync("99223");

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual("/people/zip/99223", handler.Paths.Single());
    }
    // ---------- Invalid data (both endpoints) ----------

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("\n")]
    public async Task DownloadCsvAsyncBlankBodyReturnsInvalidData(string body)
    {
        using var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok(body)));

        DownloadResult result = await Http.FastWrapper(handler).DownloadPeopleCsvAsync("Ben");

        Assert.IsFalse(result.IsSuccess);
        Assert.AreEqual(Reasons.EmptyResponse, result.FailReason);
        Assert.IsNull(result.Csv);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("\n")]
    public async Task DownloadZipAsyncBlankBodyReturnsInvalidData(string body)
    {
        using var handler = new FakeHandler((_, _) => Task.FromResult(Http.Ok(body)));

        DownloadResult result = await Http.FastWrapper(handler).DownloadZipAsync("99223");

        Assert.IsFalse(result.IsSuccess);
        Assert.AreEqual(Reasons.EmptyResponse, result.FailReason);
    }

    // ---------- Exception: HTTP status codes and network failures ----------

    [TestMethod]
    public async Task DownloadCsvAsyncErrorStatusSucceedsAfterThrowing()
    {
        int attemptCount = 0;
        int maxAttempts = 4;
        using var handler = new FakeHandler((_, _) =>
        {
            if (attemptCount < maxAttempts - 1)
            {
                attemptCount++;
                throw new HttpRequestException();
            }
            else
            {
                return Task.FromResult(Http.Ok("success"));
            }
        });

        DownloadResult result = await Http.FastWrapper(handler).DownloadPeopleCsvAsync("Ben");


        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual("success", result.Csv);
        Assert.IsNull(result.Error);
        Assert.AreEqual(3, attemptCount);
    }

    [TestMethod]
    [DataRow(HttpStatusCode.NotFound)]
    [DataRow(HttpStatusCode.InternalServerError)]
    [DataRow(HttpStatusCode.ServiceUnavailable)]
    public async Task DownloadCsvAsyncErrorStatusReturnsException(HttpStatusCode code)
    {
        using var handler = new FakeHandler((_, _) => Task.FromResult(Http.Status(code)));

        DownloadResult result = await Http.FastWrapper(handler).DownloadPeopleCsvAsync("Ben");

        Assert.IsFalse(result.IsSuccess);
        Assert.IsInstanceOfType<HttpRequestException>(result.Error);
    }

    [TestMethod]
    [DataRow(HttpStatusCode.NotFound)]
    [DataRow(HttpStatusCode.InternalServerError)]
    public async Task DownloadZipAsyncErrorStatusReturnsException(HttpStatusCode code)
    {
        using var handler = new FakeHandler((_, _) => Task.FromResult(Http.Status(code)));

        DownloadResult result = await Http.FastWrapper(handler).DownloadZipAsync("99223");

        Assert.IsFalse(result.IsSuccess);
        Assert.IsNotNull(result.Error);
        Assert.AreEqual(Reasons.RequestFailed, result.FailReason);
    }

    [TestMethod]
    public async Task DownloadCsvAsyncNetworkFailureReturnsExceptionWithOriginalError()
    {
        var boom = new HttpRequestException("no network");
        using var handler = new FakeHandler((_, _) => throw boom);

        DownloadResult result = await Http.Wrapper(handler).DownloadPeopleCsvAsync("Ben");

        Assert.IsFalse(result.IsSuccess);
        Assert.AreSame(boom, result.Error);   // original preserved for logging
    }

    [TestMethod]
    public async Task DownloadZipAsyncUnexpectedExceptionThrows()
    {
        var invalidException = new InvalidOperationException("bug");
        using var handler = new FakeHandler((_, _) => throw invalidException);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Http.Wrapper(handler).DownloadZipAsync("99223"));

        Assert.AreSame(invalidException, exception);
    }

    // ---------- Timeout: cancellation NOT requested by the caller ----------

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    public async Task DownloadCsvAsyncSucceedsAfterRetriesTimeout(int maxRetries)
    {
        using var cts = new CancellationTokenSource();
        int retryCount = 0;

        using var handler = new FakeHandler((_, ct) =>
        {
            if (retryCount < maxRetries)
            {
                retryCount++;
                throw new TaskCanceledException("timeout");
            }
            else
            {
                return Task.FromResult(Http.Ok("success"));
            }
        });

        var result = await Http.FastWrapper(handler).DownloadPeopleCsvAsync("John", cts.Token);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual(maxRetries, retryCount);
        Assert.AreEqual("success", result.Csv);
    }

    [TestMethod]
    public async Task DownloadCsvAsyncClientTimeoutReturnsTimeout()
    {
        // HttpClient reports its own timeout as TaskCanceledException
        // while the caller's token is still not cancelled.
        int retries = 0;
        int maxRetries = 4;
        using var handler = new FakeHandler((_, _) =>
        {
            retries++;
            throw new TaskCanceledException("timeout");
        });

        DownloadResult result = await Http.Wrapper(handler).DownloadPeopleCsvAsync("Ben", CancellationToken.None);

        Assert.IsFalse(result.IsSuccess);
        Assert.AreEqual(Reasons.TimedOut, result.FailReason);
        Assert.AreEqual(maxRetries, retries);
        Assert.IsNotNull(result.Error);
    }

    [TestMethod]
    public async Task DownloadZipAsyncClientTimeoutReturnsTimeout()
    {
        using var cts = new CancellationTokenSource();
        using var handler = new FakeHandler(async (_, c) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, c);
            return Http.Ok("success");
        });

        DownloadResult result = await Http.FastWrapper(handler).DownloadZipAsync("99223", cts.Token);

        Assert.IsFalse(result.IsSuccess);
        Assert.AreEqual(Reasons.TimedOut, result.FailReason);
    }

    // ---------- Cancellation: caller cancels the token ----------

    [TestMethod]
    public async Task DownloadCsvAsyncTokenAlreadyCancelledThrows()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using var handler = new FakeHandler((_, ct) => Task.FromResult(Http.Ok("a,b")));

        await Assert.ThrowsAsync<OperationCanceledException>(() => Http.Wrapper(handler).DownloadPeopleCsvAsync("Ben", cts.Token));
    }

    [TestMethod]
    public async Task DownloadZipAsyncCancelledWhileInFlightThrows()
    {
        using var cts = new CancellationTokenSource();
        using var handler = new FakeHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);   // waits until the token fires
            return Http.Ok("never");
        });

        Task<DownloadResult> job = Http.FastWrapper(handler).DownloadZipAsync("99223", cts.Token);
        await cts.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => job);
    }

    [TestMethod]
    public async Task DownloadCsvAsyncTokenIsPassedToHandler()
    {
        using var cts = new CancellationTokenSource();
        bool cancelledSeenByHandler = false;

        using var handler = new FakeHandler(async (_, ct) =>
        {
            await cts.CancelAsync();                                  // cancel while the request is in flight
            cancelledSeenByHandler = ct.IsCancellationRequested;
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            return Http.Ok("never");
        });

        await Assert.ThrowsAsync<OperationCanceledException>(() => Http.FastWrapper(handler).DownloadPeopleCsvAsync("Ben", cts.Token));

        Assert.IsTrue(cancelledSeenByHandler);             // handler saw the caller's cancel
    }

}
