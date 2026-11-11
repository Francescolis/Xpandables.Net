using Microsoft.Extensions.Caching.Memory;

namespace System.Handlers.Tests;

public sealed class CachingBehaviorTests : IDisposable
{
    private readonly IMemoryCache _cache = new MemoryCache(new MemoryCacheOptions());

    public void Dispose() => _cache.Dispose();

    // The caching behaviors prefix the request's key with its type.
    private static string Key<TRequest>(string key) => $"{typeof(TRequest).FullName}:{key}";

    [Fact]
    public async Task HandleAsync_NullRequest_ThrowsArgumentNullException()
    {
        var behavior = new CachingBehavior<CacheRequest, string>(new RequestCache(_cache));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            behavior.HandleAsync(null!, () => ValueTask.FromResult("ok")).AsTask());
    }

    [Fact]
    public async Task HandleAsync_NullNextHandler_ThrowsArgumentNullException()
    {
        var behavior = new CachingBehavior<CacheRequest, string>(new RequestCache(_cache));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            behavior.HandleAsync(new CacheRequest("k"), null!).AsTask());
    }

    [Fact]
    public async Task HandleAsync_CacheHit_ReturnsCachedValueAndDoesNotCallHandler()
    {
        var request = new CacheRequest("hit_key");
        _cache.Set(Key<CacheRequest>("hit_key"), "cached_value");
        var behavior = new CachingBehavior<CacheRequest, string>(new RequestCache(_cache));
        bool handlerCalled = false;

        string result = await behavior.HandleAsync(request, () =>
        {
            handlerCalled = true;
            return ValueTask.FromResult("new_value");
        });

        Assert.Equal("cached_value", result);
        Assert.False(handlerCalled);
    }

    [Fact]
    public async Task HandleAsync_CacheMiss_CallsHandlerAndCachesResult()
    {
        var request = new CacheRequest("miss_key");
        var behavior = new CachingBehavior<CacheRequest, string>(new RequestCache(_cache));

        string result = await behavior.HandleAsync(request, () => ValueTask.FromResult("computed"));

        Assert.Equal("computed", result);
        Assert.True(_cache.TryGetValue(Key<CacheRequest>("miss_key"), out string? cached));
        Assert.Equal("computed", cached);
    }

    [Fact]
    public async Task HandleAsync_UsesRequestCacheKey()
    {
        var request = new CacheRequest("custom_key");
        var behavior = new CachingBehavior<CacheRequest, string>(new RequestCache(_cache));

        await behavior.HandleAsync(request, () => ValueTask.FromResult("value"));

        Assert.True(_cache.TryGetValue(Key<CacheRequest>("custom_key"), out string? _));
    }

    [Fact]
    public async Task HandleAsync_UsesCustomAbsoluteExpiration()
    {
        var request = new CustomExpirationRequest("exp_key");
        var behavior = new CachingBehavior<CustomExpirationRequest, string>(new RequestCache(_cache));

        await behavior.HandleAsync(request, () => ValueTask.FromResult("value"));

        Assert.True(_cache.TryGetValue(Key<CustomExpirationRequest>("exp_key"), out string? _));
    }

    [Fact]
    public async Task HandleAsync_DoesNotCacheWhenHandlerThrows()
    {
        var request = new CacheRequest("fail_key");
        var behavior = new CachingBehavior<CacheRequest, string>(new RequestCache(_cache));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            behavior.HandleAsync(request, () => throw new InvalidOperationException("fail")).AsTask());

        Assert.False(_cache.TryGetValue("fail_key", out string? _));
    }

    [Fact]
    public async Task HandleAsync_SecondCallReturnsCachedResult_DoesNotCallHandlerAgain()
    {
        var request = new CacheRequest("repeat_key");
        var behavior = new CachingBehavior<CacheRequest, string>(new RequestCache(_cache));
        int callCount = 0;

        await behavior.HandleAsync(request, () =>
        {
            callCount++;
            return ValueTask.FromResult("first");
        });

        string second = await behavior.HandleAsync(request, () =>
        {
            callCount++;
            return ValueTask.FromResult("second");
        });

        Assert.Equal("first", second);
        Assert.Equal(1, callCount);
    }

    [Fact]
    public async Task HandleAsync_DifferentCacheKeys_DoNotInterfere()
    {
        var behavior = new CachingBehavior<CacheRequest, string>(new RequestCache(_cache));

        string resultA = await behavior.HandleAsync(new CacheRequest("key_a"), () => ValueTask.FromResult("value_a"));
        string resultB = await behavior.HandleAsync(new CacheRequest("key_b"), () => ValueTask.FromResult("value_b"));

        Assert.Equal("value_a", resultA);
        Assert.Equal("value_b", resultB);
    }
}

public sealed record CacheRequest(string CacheKey) : IRequest<string>, ICacheableRequest;

public sealed record CustomExpirationRequest(string CacheKey) : IRequest<string>, ICacheableRequest
{
    public TimeSpan AbsoluteExpirationRelativeToNow => TimeSpan.FromMinutes(1);
}
