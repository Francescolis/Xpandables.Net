/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
 ********************************************************************************/
using System.Results;

using Microsoft.Extensions.Caching.Memory;

namespace System.Handlers;

/// <summary>
/// Marker interface for requests whose results can be cached.
/// </summary>
public interface ICacheableRequest
{
	/// <summary>
	/// Gets the cache key that identifies this request's result among the requests of the same type. The caching
	/// behaviors prefix it with the request type, so two request types never share an entry.
	/// </summary>
	string CacheKey { get; }

	/// <summary>
	/// Gets the absolute expiration relative to now for the cached result.
	/// Defaults to 5 minutes when not overridden.
	/// </summary>
	TimeSpan AbsoluteExpirationRelativeToNow => TimeSpan.FromMinutes(5);

	/// <summary>
	/// Returns whether <paramref name="response"/> is cached. By default every response is, including
	/// <see langword="null"/>, except a <see cref="Result"/> that is not a success (2xx): a failure, or a redirect.
	/// </summary>
	/// <param name="response">The response the handler returned.</param>
	/// <returns><see langword="true"/> to cache the response; otherwise, <see langword="false"/>.</returns>
	bool ShouldCache(object? response) => response is not Result { IsSuccess: false };
}

/// <summary>
/// A pipeline behavior that de-duplicates void requests implementing <see cref="ICacheableRequest"/>: once a request
/// completed, a request of the same type and <see cref="ICacheableRequest.CacheKey"/> is skipped until the entry
/// expires.
/// </summary>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="ICacheableRequest"/>.</typeparam>
/// <param name="cache">The memory cache used to store and retrieve cached results.</param>
public sealed class CachingBehavior<TRequest>(IMemoryCache cache) :
	IPipelineBehavior<TRequest>
	where TRequest : class, IRequest, ICacheableRequest
{
	/// <inheritdoc/>
	public ValueTask HandleAsync(
		TRequest request,
		RequestHandler nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		return HandleCoreAsync(request, nextHandler);
	}

	private async ValueTask HandleCoreAsync(TRequest request, RequestHandler nextHandler)
	{

		string cacheKey = CacheEntries.Key(request);

		if (cache.TryGetValue(cacheKey, out _))
		{
			return;
		}

		await nextHandler().ConfigureAwait(false);

		cache.Set(cacheKey, true, CacheEntries.Options(request));
	}
}

/// <summary>
/// A pipeline behavior that caches the <typeparamref name="TResponse"/> of requests implementing
/// <see cref="ICacheableRequest"/>.
/// </summary>
/// <remarks>
/// Entries are keyed by request type and <see cref="ICacheableRequest.CacheKey"/>, have a size of 1 (so a cache with a
/// <see cref="MemoryCacheOptions.SizeLimit"/> accepts them), and are only written when
/// <see cref="ICacheableRequest.ShouldCache(object?)"/> allows it. A <see langword="null"/> response is cached too.
/// </remarks>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="ICacheableRequest"/>.</typeparam>
/// <typeparam name="TResponse">The type of the response returned by the request handler.</typeparam>
/// <param name="cache">The memory cache used to store and retrieve cached results.</param>
public sealed class CachingBehavior<TRequest, TResponse>(IMemoryCache cache) :
	IPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>, ICacheableRequest
{
	/// <inheritdoc/>
	public ValueTask<TResponse> HandleAsync(
		TRequest request,
		RequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		return HandleCoreAsync(request, nextHandler);
	}

	private async ValueTask<TResponse> HandleCoreAsync(TRequest request, RequestHandler<TResponse> nextHandler)
	{

		string cacheKey = CacheEntries.Key(request);

		if (cache.TryGetValue(cacheKey, out object? cached))
		{
			return CacheEntries.Unwrap<TResponse>(cached);
		}

		TResponse response = await nextHandler().ConfigureAwait(false);

		if (request.ShouldCache(response))
		{
			cache.Set(cacheKey, CacheEntries.Wrap(response), CacheEntries.Options(request));
		}

		return response;
	}
}

/// <summary>
/// Cache keys, entry options and the <see langword="null"/> sentinel shared by the caching behaviors.
/// </summary>
internal static class CacheEntries
{
	// IMemoryCache.TryGetValue cannot tell a stored null from a miss, so null is stored as this sentinel.
	private static readonly object NullResponse = new();

	internal static string Key<TRequest>(TRequest request)
		where TRequest : ICacheableRequest =>
		string.Concat(KeyPrefix<TRequest>.Value, request.CacheKey);

	internal static MemoryCacheEntryOptions Options(ICacheableRequest request) => new()
	{
		AbsoluteExpirationRelativeToNow = request.AbsoluteExpirationRelativeToNow,
		Size = 1
	};

	internal static object Wrap<TResponse>(TResponse response) => (object?)response ?? NullResponse;

	internal static TResponse Unwrap<TResponse>(object? cached) =>
		ReferenceEquals(cached, NullResponse) ? default! : (TResponse)cached!;

	private static class KeyPrefix<TRequest>
	{
		public static readonly string Value = typeof(TRequest).FullName + ":";
	}
}
