using Microsoft.Extensions.Caching.Memory;

namespace System.Handlers;

/// <summary>
/// Marker interface for requests whose results can be cached.
/// </summary>
public interface ICacheableRequest
{
    /// <summary>
    /// Gets the cache key that uniquely identifies this request's result.
    /// </summary>
    string CacheKey { get; }

    /// <summary>
    /// Gets the absolute expiration relative to now for the cached result.
    /// Defaults to 5 minutes when not overridden.
    /// </summary>
    TimeSpan AbsoluteExpirationRelativeToNow => TimeSpan.FromMinutes(5);
}

/// <summary>
/// A pipeline behavior that caches successful completion of void requests
/// implementing <see cref="ICacheableRequest"/>.
/// </summary>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="ICacheableRequest"/>.</typeparam>
/// <param name="cache">The memory cache used to store and retrieve cached results.</param>
public sealed class CachingBehavior<TRequest>(IMemoryCache cache) :
    IPipelineBehavior<TRequest>
    where TRequest : class, IRequest, ICacheableRequest
{
    /// <inheritdoc/>
    public async ValueTask HandleAsync(
        TRequest request,
        RequestHandler nextHandler,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(nextHandler);

        string cacheKey = request.CacheKey;

        if (cache.TryGetValue(cacheKey, out _))
        {
            return;
        }

        await nextHandler().ConfigureAwait(false);

        MemoryCacheEntryOptions options = new()
        {
            AbsoluteExpirationRelativeToNow = request.AbsoluteExpirationRelativeToNow
        };

        cache.Set(cacheKey, true, options);
    }
}

/// <summary>
/// A pipeline behavior that caches successful <typeparamref name="TResponse"/> responses for requests
/// implementing <see cref="ICacheableRequest"/>.
/// </summary>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="ICacheableRequest"/>.</typeparam>
/// <typeparam name="TResponse">The type of the response returned by the request handler.</typeparam>
/// <param name="cache">The memory cache used to store and retrieve cached results.</param>
public sealed class CachingBehavior<TRequest, TResponse>(IMemoryCache cache) :
    IPipelineBehavior<TRequest, TResponse>
    where TRequest : class, IRequest<TResponse>, ICacheableRequest
{
    /// <inheritdoc/>
    public async ValueTask<TResponse> HandleAsync(
        TRequest request,
        RequestHandler<TResponse> nextHandler,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(nextHandler);

        string cacheKey = request.CacheKey;

        if (cache.TryGetValue(cacheKey, out TResponse? cached) && cached is { } cachedResult)
        {
            return cachedResult;
        }

        TResponse response = await nextHandler().ConfigureAwait(false);

        MemoryCacheEntryOptions options = new()
        {
            AbsoluteExpirationRelativeToNow = request.AbsoluteExpirationRelativeToNow
        };

        cache.Set(cacheKey, response, options);

        return response;
    }
}
