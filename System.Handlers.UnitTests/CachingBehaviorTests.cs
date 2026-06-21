using Microsoft.Extensions.Caching.Memory;

namespace System.Handlers.UnitTests;

public sealed class CachingBehaviorTests : IDisposable
{
    private readonly IMemoryCache _cache = new MemoryCache(new MemoryCacheOptions());

    public void Dispose() => _cache.Dispose();

    [Fact]
    public async Task HandleAsync_WhenCacheHit_ReturnsCachedValue()
    {
        var request = new CacheTestRequest("hit_key");
        _cache.Set("hit_key", "cached_value");
        var behavior = new CachingBehavior<CacheTestRequest, string>(_cache);
        var handlerCalled = false;

        var result = await behavior.HandleAsync(request, () =>
        {
            handlerCalled = true;
            return ValueTask.FromResult("new_value");
        });

        Assert.Equal("cached_value", result);
        Assert.False(handlerCalled);
    }

    [Fact]
    public async Task HandleAsync_WhenCacheMiss_CallsHandlerAndCachesResult()
    {
        var request = new CacheTestRequest("miss_key");
        var behavior = new CachingBehavior<CacheTestRequest, string>(_cache);

        var result = await behavior.HandleAsync(request, () => ValueTask.FromResult("computed"));

        Assert.Equal("computed", result);
        Assert.True(_cache.TryGetValue("miss_key", out string? cached));
        Assert.Equal("computed", cached);
    }

    [Fact]
    public async Task HandleAsync_UsesRequestCacheKey()
    {
        var request = new CacheTestRequest("custom_key");
        var behavior = new CachingBehavior<CacheTestRequest, string>(_cache);

        await behavior.HandleAsync(request, () => ValueTask.FromResult("value"));

        Assert.True(_cache.TryGetValue("custom_key", out string? _));
    }

    [Fact]
    public async Task HandleAsync_NullRequest_ThrowsArgumentNullException()
    {
        var behavior = new CachingBehavior<CacheTestRequest, string>(_cache);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            behavior.HandleAsync(null!, () => ValueTask.FromResult("ok")).AsTask());
    }

    [Fact]
    public async Task HandleAsync_NullNextHandler_ThrowsArgumentNullException()
    {
        var behavior = new CachingBehavior<CacheTestRequest, string>(_cache);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            behavior.HandleAsync(new CacheTestRequest("k"), null!).AsTask());
    }
}

public sealed record CacheTestRequest(string CacheKey) : IRequest<string>, ICacheableRequest;
