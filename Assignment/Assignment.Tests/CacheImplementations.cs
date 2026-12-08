namespace Assignment.Tests;

/// <summary>The thread-safe cache implementations every shared test runs against.</summary>
public enum CacheKind
{
    /// <summary><see cref="ZipLookupCache"/>: Lock + TaskCompletionSource.</summary>
    LockAndTaskCompletionSource,

    /// <summary><see cref="LazyZipLookupCache"/>: ConcurrentDictionary of Lazy tasks.</summary>
    ConcurrentDictionaryOfLazy,
}

public static class CacheImplementations
{
    /// <summary>Source for <c>[DynamicData]</c>: one row per implementation.</summary>
    public static IEnumerable<object[]> All =>
    [
        [CacheKind.LockAndTaskCompletionSource],
        [CacheKind.ConcurrentDictionaryOfLazy],
    ];

    public static IZipCache Create(CacheKind kind, IZipLookup lookup) => kind switch
    {
        CacheKind.LockAndTaskCompletionSource => new ZipLookupCache(lookup),
        CacheKind.ConcurrentDictionaryOfLazy => new LazyZipLookupCache(lookup),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static IZipCache Create(CacheKind kind, IZipLookup lookup, int maxConcurrentLookups) => kind switch
    {
        CacheKind.LockAndTaskCompletionSource => new ZipLookupCache(lookup, maxConcurrentLookups),
        CacheKind.ConcurrentDictionaryOfLazy => new LazyZipLookupCache(lookup, maxConcurrentLookups),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}
