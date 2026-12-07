# Assignment 10 - Thread-Safe ZIP Lookup Cache

## Overview

Implemented a thread-safe ZIP lookup cache that prevents duplicate service lookups, supports concurrent requests, tracks cache statistics, and handles exceptions and cancellation independently between callers. Both extra-credit objectives were also implemented.

## Instructions

### 1. Prove the bug first

- Write a test that **fails reliably** against `NaiveZipCache` because two concurrent requests for the same ZIP code both call `IZipLookup`. ✔
    - Implemented a deterministic test that initially failed because two requests for the same ZIP code resulted in two service calls rather than one.
    - **Reference:** `ZipLookupCacheTests.cs` — `ConcurrentRequestsForSameZipPerformOneLookup()`.
    - Use a fake `IZipLookup` that returns a `TaskCompletionSource<Location>.Task` you control (a "gate"), so you decide exactly when a lookup finishes. ✔
        - Implemented a gated fake that allows tests to manually complete an outstanding lookup.
        - **Reference:** `GatedZipLookup.cs` — `LookupAsync()` and `Complete()`.
    - Do **not** use `Thread.Sleep`, `Task.Delay`, or timing to force the race. ✔
        - Both requests are initiated before completing the gate, ensuring that they overlap without relying on timing.

- Commit this failing test **before** you fix anything, so the commit history shows the bug being caught. ✔
    - The failing test was committed before implementing `ZipLookupCache`. The same test subsequently passed against the corrected implementation.
    - **Reference:** Commit `30e98e6` — `test: demonstrate duplicate lookups in naive ZIP cache`.
    - **Correction:** Commit `4b1b2bc` — `feat: implement thread-safe ZIP cache with statistics and cancellation`.

- In your PR description, explain why the naive cache makes duplicate lookups even on a single thread, and name at least one other thread-safety bug in `NaiveZipCache`. ✔
    - The naive cache does not insert a location into the dictionary until after the asynchronous lookup finishes. When the first request reaches the `await` statement, another request can execute, find that the ZIP code is still missing, and initiate a duplicate lookup.
    - Additionally, the dictionary is not protected against concurrent access, and the hit and miss counters use non-atomic increment operations. Concurrent threads could therefore corrupt the dictionary or lose updates to the statistics.
    - **Reference:** `NaiveZipCache.cs` — `GetAsync()`, `_Cache`, `Hits++`, and `Misses++`.

### 2. Make it thread-safe

Create a `ZipLookupCache` class with `GetAsync(string zipCode, CancellationToken cancellationToken = default)`. ✔

- Concurrent requests for the same ZIP code result in **exactly one** call to `IZipLookup`. Every caller receives the same result. ✔
    - The corrected cache stores tasks rather than completed locations. A shared task is inserted into the dictionary before the service lookup begins, allowing subsequent callers to await the same lookup.
    - **Reference:** `ZipLookupCache.cs` — `GetAsync()`.
    - **Tests:** `ConcurrentRequestsForSameZipPerformOneLookup()`, `InFlightRequestsCountAsHits()`, and `CompletedLookupIsCached()`.

- Requests for **different** ZIP codes do not wait on each other. ✔
    - The dictionary lock is released before initiating or awaiting the lookup, allowing different ZIP codes to be processed independently when the optional concurrency limiter is not enabled.
    - **Reference:** `ZipLookupCache.cs` — `GetAsync()` and `CompleteLookupAsync()`.
    - **Test:** `DifferentZipCodesDoNotWaitForEachOther()`.

- Protect shared state with a `System.Threading.Lock`. Do not hold the lock while calling `IZipLookup` or awaiting anything. ✔
    - A `Lock` protects dictionary access, entry creation, and entry removal. Service calls and asynchronous waits occur outside the lock.
    - **Reference:** `ZipLookupCache.cs` — `_Lock`, `GetAsync()`, and `RemoveEntry()`.
    - Use a `TaskCompletionSource<Location>` to publish a task that other callers can await before the lookup has started. ✔
        - A `TaskCompletionSource<Location>` is created on a cache miss, and its task is published before invoking the underlying service.
        - `RunContinuationsAsynchronously` prevents task completion from executing waiting continuations inline.
        - **Reference:** `ZipLookupCache.cs` — `GetAsync()` and `CompleteLookupAsync()`.

- In your PR description, explain why `ConcurrentDictionary.GetOrAdd(key, factory)` by itself would **not** guarantee a single lookup. ✔
    - Although `ConcurrentDictionary` protects its internal data, the value factory passed to `GetOrAdd()` can execute multiple times concurrently. Only one resulting value is stored, but multiple service calls may have already been initiated.
    - The alternative implementation addresses this by storing `Lazy<Task<Location>>` entries and allowing only the caller whose candidate was inserted to initiate the underlying lookup.
    - **Reference:** `ConcurrentZipLookupCache.cs` — `GetAsync()`, `_Cache`, and `ReferenceEquals(candidate, entry)`.

### 3. Statistics

- Expose hit and miss counts. A miss is a request that started a lookup. A hit is a request served by an existing entry, whether it is completed or still in flight. ✔
    - Both cache implementations expose public `Hits` and `Misses` properties. Existing tasks count as hits regardless of whether their lookup has completed.
    - **Reference:** `ZipLookupCache.cs`, `ConcurrentZipLookupCache.cs`, and `IZipLookupCache.cs`.
    - **Tests:** `CompletedLookupIsCached()`, `InFlightRequestsCountAsHits()`, and `ConcurrentStressTest()`.

- Update the counts with `Interlocked`, not `++`. ✔
    - Both implementations use `Interlocked.Increment()` to atomically update their hit and miss counters. `Volatile.Read()` is used when accessing the counters.
    - **Reference:** `ZipLookupCache.cs` and `ConcurrentZipLookupCache.cs` — `_Hits`, `_Misses`, `Hits`, `Misses`, and `GetAsync()`.

### 4. Exception handling

- If a lookup fails, every caller waiting on it observes the **same exception instance**, unwrapped (not an `AggregateException`). ✔
    - Service exceptions are propagated through the shared `TaskCompletionSource`. Awaiting the shared task propagates the original exception rather than wrapping it in an `AggregateException`.
    - Tests use `Assert.AreSame()` to verify exception reference identity.
    - **Reference:** `ZipLookupCache.cs` and `ConcurrentZipLookupCache.cs` — `CompleteLookupAsync()`.
    - **Tests:** `FailedLookupSharesExceptionAndAllowsRetry()` and `SynchronousExceptionDoesNotLeaveWaitersHanging()`.

- Failed lookups are **not** cached. The next request for that ZIP code tries again. ✔
    - Failed entries are removed from the dictionary before the shared task is completed with the exception, allowing subsequent requests to initiate a new lookup.
    - **Reference:** `ZipLookupCache.cs` — `RemoveEntry()` and `CompleteLookupAsync()`; `ConcurrentZipLookupCache.cs` — `CompleteLookupAsync()`.
    - **Tests:** `FailedLookupSharesExceptionAndAllowsRetry()` and `AlreadyFaultedTaskIsNotCached()`.

- This must hold whether `IZipLookup` returns a faulted task **or** throws before it returns a task. Waiters must never hang. ✔
    - The service invocation and its asynchronous wait are contained within the same `try` block. This allows both synchronous exceptions and faulted tasks to be handled.
    - The shared task is completed with the exception so that existing waiters are notified of the failure.
    - **Reference:** `ZipLookupCache.cs` and `ConcurrentZipLookupCache.cs` — `CompleteLookupAsync()`.
    - **Tests:** `AlreadyFaultedTaskIsNotCached()`, `FailedLookupSharesExceptionAndAllowsRetry()`, and `SynchronousExceptionDoesNotLeaveWaitersHanging()`.

- Validate arguments as in Assignment 8, with the correct parameter names. ✔
    - Null lookup services are rejected using `ArgumentNullException`. Null, empty, and whitespace ZIP codes are rejected using `ArgumentException.ThrowIfNullOrWhiteSpace()`.
    - Tests verify both the exception types and their parameter names.
    - **Reference:** `ZipLookupCache.cs` and `ConcurrentZipLookupCache.cs` — constructors and `GetAsync()`.
    - **Tests:** `NullLookupThrowsArgumentNullException()`, `NullZipCodeThrowsArgumentNullException()`, and `InvalidZipCodeThrowsArgumentException()`.

### 5. Cancellation

- A caller's `CancellationToken` cancels only **that caller's wait**. Other callers waiting on the same ZIP code still receive the result, and the shared lookup keeps running. ✔
    - `Task.WaitAsync(cancellationToken)` allows callers to cancel their individual waits. The underlying lookup receives `CancellationToken.None`, preventing individual callers from canceling the shared service operation.
    - **Reference:** `ZipLookupCache.cs` and `ConcurrentZipLookupCache.cs` — `GetAsync()` and `CompleteLookupAsync()`.
    - **Test:** `CallerCancellationDoesNotCancelSharedLookup()`.

- Canceled lookups are not cached. ✔
    - If the underlying service operation is canceled, the corresponding cache entry is removed and the shared task is marked as canceled. Subsequent requests can retry the lookup.
    - **Reference:** `ZipLookupCache.cs` and `ConcurrentZipLookupCache.cs` — `CompleteLookupAsync()`.
    - **Test:** `CanceledLookupIsNotCached()`.

- A request with an already-canceled token does not start a lookup. ✔
    - `ThrowIfCancellationRequested()` is called before accessing the cache, updating statistics, or initiating a service lookup.
    - **Reference:** `ZipLookupCache.cs` and `ConcurrentZipLookupCache.cs` — `GetAsync()`.
    - **Test:** `AlreadyCanceledRequestDoesNotStartLookup()`.

### 6. Tests

- Test every requirement above using gated fakes. Assert on outcomes (call counts, results, exception instances, statistics), never on elapsed time. ✔
    - Implemented gated and configurable fake lookup services to simulate successful lookups, exceptions, cancellation, and retries without making real HTTP requests.
    - Tests assert on service call counts, returned locations, exception reference identity, cache statistics, and task completion states.
    - **Reference:** `GatedZipLookup.cs`, `DelegateZipLookup.cs`, and `ZipLookupCacheTests.cs`.

- Add one stress test that makes at least 1,000 concurrent requests across several ZIP codes from multiple threads (for example with `Task.Run`). Verify there is exactly one lookup per ZIP code and that the statistics add up. ✔
    - The stress test creates 1,000 requests across five ZIP codes using `Task.Run`. Gates remain closed until all requests have accessed the cache.
    - Each implementation is tested against the following expected outcomes:
        - Total requests: 1,000.
        - Unique ZIP codes: 5.
        - Underlying service lookups: 5.
        - Cache misses: 5.
        - Cache hits: 995.
        - Every request receives the correct location.
    - **Reference:** `ZipLookupCacheTests.cs` — `ConcurrentStressTest()`.

- Your tests must pass every run. Run the suite many times before submitting. ✔
    - The original implementation's 17 test cases passed 25 consecutive test runs, representing 425 successful test executions and 25,000 stress test requests.
    - After adding the alternative cache implementation, all 34 parameterized test cases passed.
    - After implementing both extra-credit objectives, all 44 test cases passed.
    - No failures were observed during the repeated mandatory test runs.

## Extra Credit

- Write a second implementation using `ConcurrentDictionary<string, Lazy<Task<Location>>>`, and run **the same tests** against both implementations. ✔
    - Implemented `ConcurrentZipLookupCache` using a `ConcurrentDictionary` containing lazy shared tasks.
    - Only the caller whose candidate is inserted into the dictionary initiates the underlying lookup. The lazy initializer creates the shared task without executing the lookup service itself.
    - Both implementations use a common `IZipLookupCache` interface. Parameterized tests use `[DataRow]` and a shared factory to execute the same test cases against both implementations.
    - All 34 shared test cases passed, including the stress test for each implementation.
    - **Reference:** `ConcurrentZipLookupCache.cs`, `IZipLookupCache.cs`, and `ZipLookupCacheTests.cs` — `CreateCache()`.

- Limit how many lookups can be in flight at once with a `SemaphoreSlim`, dispose it correctly, and prove the limit with gated tests. ✔
    - Implemented a reusable `LimitedZipLookup` decorator that uses `SemaphoreSlim` to enforce a configurable limit on simultaneous service lookups.
    - The decorator can be used with either cache implementation without duplicating concurrency-limiting logic. Cache hits do not consume semaphore permits.
    - Semaphore permits are released in a `finally` block, including when an underlying lookup fails or is canceled.
    - Implemented `IAsyncDisposable` to reject new lookup requests once disposal begins, allow active and queued requests to finish, and safely dispose of the semaphore.
    - Gated tests verify that additional lookups wait when the concurrency limit is reached and proceed when a permit becomes available.
    - **Reference:** `LimitedZipLookup.cs` — `LookupAsync()`, `DisposeAsync()`, and `FinishDisposal()`.
    - **Tests:**
        - `ConcurrentLookupsRespectSemaphoreLimit()`.
        - `UnsuccessfulLookupReleasesSemaphorePermit()`.
        - `DisposalWaitsForActiveAndQueuedLookups()`.
        - `InvalidConcurrencyLimitThrowsArgumentException()`.
        - `NullLimitedLookupThrowsArgumentNullException()`.

## Fundamentals

- Target all projects at .NET 10 (`net10.0`) and use the latest `LangVersion`. ✔
    - Both projects inherit their target framework and language version from the shared build configuration.
    - **Reference:** `Directory.Build.props` — `TargetFramework` and `LangVersion`.

- Enable nullable reference types, .NET analyzers, and code style enforcement for all projects. ✔
    - All required analyzer and nullable reference settings are enabled through the shared build configuration.
    - **Reference:** `Directory.Build.props` — `Nullable`, `EnableNETAnalyzers`, and `EnforceCodeStyleInBuild`.

- Ensure there are no build errors or warnings, including analyzer warnings. ✔
    - The completed solution builds successfully with warnings and analyzer warnings treated as errors.
    - **Reference:** `Directory.Build.props` — `TreatWarningsAsErrors` and `CodeAnalysisTreatWarningsAsErrors`.

- All of the above should be unit tested. ✔
    - The final suite contains 44 test cases covering the functional requirements and both extra-credit objectives.
    - Project configuration and analyzer compliance are additionally verified through successful builds.
    - **Reference:** `ZipLookupCacheTests.cs` and `Directory.Build.props`.

- Choose simplicity over complexity. No console app, HTTP calls, or PLINQ are required. ✔
    - The implementation remains a standalone class library with a separate test project. Fake lookup services are used instead of HTTP requests.
    - Both implementations share a common interface and test suite. The optional semaphore decorator avoids duplicating concurrency-limiting and disposal logic.
    - **Reference:** `Assignment.csproj`, `Assignment.Tests.csproj`, and `Assignment.slnx`.

## Final Testing Summary

| Test Category | Passed |
| --- | ---: |
| Lock-based cache implementation | 17/17 |
| ConcurrentDictionary cache implementation | 17/17 |
| Semaphore concurrency limiting | 2/2 |
| Semaphore failure and cancellation handling | 4/4 |
| Asynchronous disposal | 1/1 |
| Semaphore argument validation | 3/3 |
| **Total** | **44/44** |

- Failed tests: 0.
- Skipped tests: 0.
- Build errors: 0.
- Build warnings: 0.
- Both extra-credit objectives implemented and tested.

The completed implementation satisfies the mandatory assignment objectives and both extra-credit objectives based on the successful build and test results.
