using System.Net;

using ForceConnector.Core.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
namespace ForceConnector.Tests;

[TestClass]
public class RetryPolicyTester
{
    [TestMethod]
    public async Task ExecuteAsyncSucceedsImmediately()
    {
        int calls = 0;

        int result =
            await RetryPolicy.ExecuteAsync(() =>
            {
                calls++;
                return Task.FromResult(5);
            });

        Assert.AreEqual(1, calls);
        Assert.AreEqual(5, result);
    }
    [TestMethod]
    public async Task ExecuteAsyncRetriesBeforeSuccess()
    {

        int calls = 0;

        int result =
            await RetryPolicy.ExecuteAsync(() =>
            {
                calls++;

                if (calls < 3)
                {
                    throw new HttpRequestException();
                }

                return Task.FromResult(99);
            });

        Assert.AreEqual(3, calls);
        Assert.AreEqual(99, result);
    }
    [TestMethod]
    public async Task ExecuteAsyncThrowsAfterMaxAttempts()
    {
        int calls = 0;

        await Assert.ThrowsAsync<HttpRequestException>(
                () => RetryPolicy.ExecuteAsync<int>(() =>
                {
                    calls++;
                    throw new HttpRequestException();
                }));

        Assert.AreEqual(RetryPolicy.MaxAttempts, calls);
    }

    [TestMethod]
    public async Task ExecuteAsyncPropagatesCallerCancellationWithoutRetrying()
    {
        int calls = 0;
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => RetryPolicy.ExecuteAsync<int>(
                () =>
                {
                    calls++;
                    throw new OperationCanceledException(
                        cancellation.Token);
                },
                cancellation.Token));

        Assert.AreEqual(1, calls);
    }
    [TestMethod]
    public async Task ExecuteAsyncRetriesInvalidDataException()
    {
        int calls = 0;

        await Assert.ThrowsAsync<InvalidDataException>(
            () => RetryPolicy.ExecuteAsync<int>(() =>
            {
                calls++;

                throw new InvalidDataException(
                    "Bad location CSV.");
            }));

        Assert.AreEqual(RetryPolicy.MaxAttempts, calls);
    }

    [TestMethod]
    public async Task ExecuteAsyncDoesNotRetryNotFound()
    {
        int calls = 0;

        HttpRequestException exception =
            await Assert.ThrowsAsync<HttpRequestException>(
                () => RetryPolicy.ExecuteAsync<int>(() =>
                {
                    calls++;
                    throw new HttpRequestException(
                        "Not found.",
                        null,
                        HttpStatusCode.NotFound);
                }));

        Assert.AreEqual(1, calls);
        Assert.AreEqual(HttpStatusCode.NotFound, exception.StatusCode);
    }

    [TestMethod]
    public async Task ExecuteAsyncRetriesTimeoutUntilSuccess()
    {
        int calls = 0;

        string result =
            await RetryPolicy.ExecuteAsync(() =>
            {
                calls++;

                if (calls < 3)
                {
                    // What a per-request timeout looks like when the
                    // caller has not asked to cancel.
                    throw new TaskCanceledException();
                }

                return Task.FromResult("ok");
            },
            CancellationToken.None);

        Assert.AreEqual(3, calls);
        Assert.AreEqual("ok", result);
    }

    [TestMethod]
    public async Task ExecuteAsyncDoesNotCatchUnexpectedExceptions()
    {
        int calls = 0;

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => RetryPolicy.ExecuteAsync<int>(() =>
            {
                calls++;
                throw new InvalidOperationException("Bug.");
            }));

        Assert.AreEqual(1, calls);
    }

    [TestMethod]
    public async Task ExecuteAsyncStopsRetryingWhenCanceledDuringBackoff()
    {
        int calls = 0;
        using CancellationTokenSource cancellation = new();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => RetryPolicy.ExecuteAsync<int>(
                () =>
                {
                    calls++;
                    cancellation.Cancel();
                    throw new HttpRequestException("Transient.");
                },
                cancellation.Token));

        Assert.AreEqual(1, calls);
    }

    [TestMethod]
    public void GetRetryDelayGrowsExponentiallyWithJitter()
    {
        for (int attempt = 1; attempt <= 4; attempt++)
        {
            int baseDelay = 100 * (1 << (attempt - 1));

            TimeSpan delay = RetryPolicy.GetRetryDelay(attempt);

            Assert.IsGreaterThanOrEqualTo(baseDelay, delay.TotalMilliseconds);
            Assert.IsLessThan(baseDelay + 100, delay.TotalMilliseconds);
        }
    }

    [TestMethod]
    public void GetRetryDelayIsCappedAtOneSecondPlusJitter()
    {
        TimeSpan delay = RetryPolicy.GetRetryDelay(30);

        Assert.IsGreaterThanOrEqualTo(1_000, delay.TotalMilliseconds);
        Assert.IsLessThan(1_100, delay.TotalMilliseconds);
    }

    [TestMethod]
    public void GetRetryDelayAddsRandomJitter()
    {
        HashSet<TimeSpan> delays = [];

        for (int sample = 0; sample < 50; sample++)
        {
            delays.Add(RetryPolicy.GetRetryDelay(1));
        }

        // Fifty samples drawn from 100 possible jitter values are
        // all identical with negligible probability.
        Assert.IsGreaterThan(1, delays.Count);
    }

    [TestMethod]
    public void GetRetryDelayRejectsAttemptsBelowOne()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => RetryPolicy.GetRetryDelay(0));
    }

    [TestMethod]
    public async Task ExecuteAsyncWaitsBetweenAttempts()
    {
        int calls = 0;
        System.Diagnostics.Stopwatch stopwatch =
            System.Diagnostics.Stopwatch.StartNew();

        await RetryPolicy.ExecuteAsync(() =>
        {
            calls++;

            if (calls < 3)
            {
                throw new HttpRequestException("Transient.");
            }

            return Task.FromResult(calls);
        });

        stopwatch.Stop();

        // Two retries wait at least 100ms + 200ms of backoff.
        Assert.IsGreaterThanOrEqualTo(290, stopwatch.ElapsedMilliseconds);
    }
}
