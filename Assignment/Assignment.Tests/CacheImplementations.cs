namespace Assignment.Tests;

/// <summary>The thread-safe cache implementations every shared test runs against.</summary>
public enum CacheKind
{
    /// <summary><see cref="ZipLookupCache"/>: Lock + TaskCompletionSource.</summary>
    LockAndTaskCompletionSource,
}

public static class CacheImplementations
{
    /// <summary>Source for <c>[DynamicData]</c>: one row per implementation.</summary>
    public static IEnumerable<object[]> All =>
    [
        [CacheKind.LockAndTaskCompletionSource],
    ];

    public static IZipCache Create(CacheKind kind, IZipLookup lookup) => kind switch
    {
        CacheKind.LockAndTaskCompletionSource => new ZipLookupCache(lookup),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}
