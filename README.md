# Assignment 10 - Thread-Safe ZIP Lookup Cache

## Overview

This assignment uses the same ZIP lookup theme as Assignment 9, but is a **standalone class-library exercise**, not a continuation of your Assignment 8 or 9 code. You will build a cache that many callers can use **at the same time** without corrupting its data, without making duplicate lookups, and without letting one caller's failure or cancellation break things for everyone else.

The purpose of this assignment is to learn **thread safety and synchronization** (`Lock`, `Interlocked`, `TaskCompletionSource<T>`) while reinforcing **async/await**, **exception handling**, and **testing**.

This assignment is intentionally smaller than Assignments 8 and 9. You do **not** need the previous assignments' code, the people-enrichment pipeline, or the Assignment 9 endpoints.

## DATES

- Homework is due on Monday, December 7 at 11:59PM.
- Peer review is due by Wednesday, December 9 at 11:59PM.
- Final corrections are due by Thursday, December 10 at 11:59PM.

## Reading

- Essential C#: Thread Synchronization (`lock`, `System.Threading.Lock`, `Interlocked`, concurrent collections).
- Essential C#: Task-Based Asynchronous Pattern (`TaskCompletionSource<T>`, cancellation).
- The in-class synchronization samples, especially `01-RaceCondition.cs`, `04-LockType.cs`, `09-ConcurrentCollections.cs`, and `14-TaskCompletionSource.cs`.
- [`System.Threading.Lock`](https://learn.microsoft.com/dotnet/api/system.threading.lock), [`Interlocked`](https://learn.microsoft.com/dotnet/api/system.threading.interlocked), [`TaskCompletionSource<TResult>`](https://learn.microsoft.com/dotnet/api/system.threading.tasks.taskcompletionsource-1), and [`Task.WaitAsync`](https://learn.microsoft.com/dotnet/api/system.threading.tasks.task.waitasync).

## Starter Code

Start from the supplied `Assignment\Assignment.slnx` solution. Implement the cache in the `Assignment` class library and write tests in `Assignment.Tests`, using fake `IZipLookup` implementations instead of real HTTP services.

| File | Purpose |
| --- | --- |
| `Location.cs` | The `City` and `State` for a ZIP code. |
| `IZipLookup.cs` | The (slow, unreliable) service being cached. Your tests provide fakes for it. |
| `NaiveZipCache.cs` | A cache that works on a single thread but is **not** thread-safe. |

## Instructions

### 1. Prove the bug first

- Write a test that **fails reliably** against `NaiveZipCache` because two concurrent requests for the same ZIP code both call `IZipLookup`. ❌✔
  - Use a fake `IZipLookup` that returns a `TaskCompletionSource<Location>.Task` you control (a "gate"), so you decide exactly when a lookup finishes.
  - Do **not** use `Thread.Sleep`, `Task.Delay`, or timing to force the race.
- Commit this failing test **before** you fix anything, so the commit history shows the bug being caught. ❌✔
- In your PR description, explain why the naive cache makes duplicate lookups even on a single thread, and name at least one other thread-safety bug in `NaiveZipCache`. ✔

The naive cache checks the dictionary, awaits the lookup, and then stores the result. Even on one thread, a second request can run while the first is awaiting. It sees the same miss and starts another lookup. The gated test in `6a2837d` shows this.

The naive cache also reads and writes the dictionary without a lock. Its `++` counters can lose updates when multiple threads increment them.

### 2. Make it thread-safe

Create a `ZipLookupCache` class (you may rename/replace `NaiveZipCache`) with `GetAsync(string zipCode, CancellationToken cancellationToken = default)`.

- Concurrent requests for the same ZIP code result in **exactly one** call to `IZipLookup`. Every caller receives the same result. ❌✔
- Requests for **different** ZIP codes do not wait on each other. ❌✔
- Protect shared state with a `System.Threading.Lock`. Do not hold the lock while calling `IZipLookup` or awaiting anything. ❌✔
  - Hint: a `TaskCompletionSource<Location>` lets you publish a task that other callers can await **before** the lookup has started.
- In your PR description, explain why `ConcurrentDictionary.GetOrAdd(key, factory)` by itself would **not** guarantee a single lookup. ✔

`ConcurrentDictionary.GetOrAdd(key, factory)` can run the factory more than once for the same key. Only one value gets stored, but the factory could already have started multiple lookups. The cache publishes a shared task under a lock and starts the lookup after releasing the lock.

### 3. Statistics

- Expose hit and miss counts. A miss is a request that started a lookup. A hit is a request served by an existing entry, whether it is completed or still in flight. ❌✔
- Update the counts with `Interlocked`, not `++`. ❌✔

### 4. Exception handling

- If a lookup fails, every caller waiting on it observes the **same exception instance**, unwrapped (not an `AggregateException`). ❌✔
- Failed lookups are **not** cached. The next request for that ZIP code tries again. ❌✔
- This must hold whether `IZipLookup` returns a faulted task **or** throws before it returns a task. Waiters must never hang. ❌✔
- Validate arguments as in Assignment 8, with the correct parameter names. ❌✔

### 5. Cancellation

- A caller's `CancellationToken` cancels only **that caller's wait**. Other callers waiting on the same ZIP code still receive the result, and the shared lookup keeps running. ❌✔
- Canceled lookups are not cached. ❌✔
- A request with an already-canceled token does not start a lookup. ❌✔

### 6. Tests

- Test every requirement above using gated fakes. Assert on outcomes (call counts, results, exception instances, statistics), never on elapsed time. ❌✔
- Add one stress test that makes at least 1,000 concurrent requests across several ZIP codes from multiple threads (for example with `Task.Run`). Verify there is exactly one lookup per ZIP code and that the statistics add up. ❌✔
- Your tests must pass every run. Run the suite many times before submitting. ❌✔

## Extra Credit

- Write a second implementation using `ConcurrentDictionary<string, Lazy<Task<Location>>>`, and run **the same tests** against both implementations (for example with `[DynamicData]`). ❌✔
- Limit how many lookups can be in flight at once with a `SemaphoreSlim`, dispose it correctly, and prove the limit with gated tests. ❌✔

## Fundamentals

- Target all projects at .NET 10 (`net10.0`) and use the latest `LangVersion`. ✔
- Enable nullable reference types, .NET analyzers, and code style enforcement for all projects. ✔
- Ensure there are no build errors or warnings, including analyzer warnings. ❌✔
- All of the above should be unit tested. ❌✔
- Choose simplicity over complexity. No console app, HTTP calls, or PLINQ are required. ❌✔
