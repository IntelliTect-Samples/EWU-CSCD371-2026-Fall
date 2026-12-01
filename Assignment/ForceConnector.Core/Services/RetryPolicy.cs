using System.Net;

namespace ForceConnector.Core.Services;

/// <summary>
/// Simple retry helper with exponential backoff and jitter.
/// Retries transient failures (HTTP errors other than 404,
/// invalid data, and timeouts) but never the caller's own cancellation.
/// </summary>
public sealed class RetryPolicy
{
    /// <summary>
    /// Roughly a third of requests to the endpoints fail at random, so
    /// ten attempts keep the chance of losing a good person to bad luck
    /// near 0.001% (about one run in a thousand loses anyone).
    /// </summary>
    public const int MaxAttempts = 10;
    private const int BaseDelayMilliseconds = 100;
    private const int MaxDelayMilliseconds = 1_000;

    public static async Task<T> ExecuteAsync<T>(
        Func<Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);

        Exception? lastException = null;

        for (int attempt = 1;
            attempt <= MaxAttempts;
            attempt++)
        {
            try
            {
                return await operation();
            }
            catch (HttpRequestException ex)
                when (ex.StatusCode != HttpStatusCode.NotFound)
            {
                lastException = ex;

                if (attempt == MaxAttempts)
                {
                    throw;
                }

                await DelayBeforeRetryAsync(
                    attempt,
                    cancellationToken);
            }
            catch (InvalidDataException ex)
            {
                lastException = ex;

                if (attempt == MaxAttempts)
                {
                    throw;
                }

                await DelayBeforeRetryAsync(
                    attempt,
                    cancellationToken);
            }
            catch (OperationCanceledException)
                when (!cancellationToken.IsCancellationRequested)
            {
                if (attempt == MaxAttempts)
                {
                    throw;
                }

                await DelayBeforeRetryAsync(
                    attempt,
                    cancellationToken);
            }
        }

        throw lastException!;
    }

    /// <summary>
    /// Gets the delay before the retry that follows the given attempt:
    /// an exponential backoff (100ms, 200ms, 400ms, 800ms, then capped at 1s)
    /// plus a random jitter of up to 100ms.
    /// </summary>
    public static TimeSpan GetRetryDelay(int attempt)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);

        int exponentialDelay =
            Math.Min(
                MaxDelayMilliseconds,
                BaseDelayMilliseconds * (1 << Math.Min(attempt - 1, 16)));

        int jitter = Random.Shared.Next(0, BaseDelayMilliseconds);

        return TimeSpan.FromMilliseconds(exponentialDelay + jitter);
    }

    private static Task DelayBeforeRetryAsync(
        int attempt,
        CancellationToken cancellationToken)
    {
        return Task.Delay(
            GetRetryDelay(attempt),
            cancellationToken);
    }
}
