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
using System.Collections.Concurrent;
using System.Globalization;
using System.Results;

using Microsoft.Extensions.Caching.Memory;

namespace System.Handlers;

/// <summary>
/// Marker interface for requests whose results can be cached.
/// </summary>
public interface ICacheableRequest
{
	/// <summary>
	/// Gets the cache key that identifies this request's result among the requests of the same type and
	/// <see cref="CacheScope"/>.
	/// </summary>
	string CacheKey { get; }

	/// <summary>
	/// Gets the scope of the cached result: <see langword="null"/> (the default) when the response is the same for
	/// every caller; the caller's identity — a user id, a tenant id — when the response depends on who asks, so that a
	/// caller is never served another caller's result. Entries are keyed by request type, scope and
	/// <see cref="CacheKey"/>.
	/// </summary>
	string? CacheScope => null;

	/// <summary>
	/// Gets the absolute expiration relative to now for the cached result.
	/// Defaults to 5 minutes when not overridden.
	/// </summary>
	TimeSpan AbsoluteExpirationRelativeToNow => TimeSpan.FromMinutes(5);

	/// <summary>
	/// Returns whether <paramref name="response"/> is cached. By default every response is, including
	/// <see langword="null"/>, except a <see cref="Result"/> that is not a success (2xx): a failure, or a redirect.
	/// A response that is not cached is still returned to the concurrent misses that waited for its run.
	/// </summary>
	/// <param name="response">The response the handler returned.</param>
	/// <returns><see langword="true"/> to cache the response; otherwise, <see langword="false"/>.</returns>
	bool ShouldCache(object? response) => response is not Result { IsSuccess: false };
}

/// <summary>
/// Removes cached results of <see cref="ICacheableRequest"/> requests, for a write that makes them stale.
/// </summary>
public interface IRequestCache
{
	/// <summary>
	/// Removes the cached result of the request type <typeparamref name="TRequest"/> with <paramref name="cacheKey"/>
	/// in <paramref name="scope"/>. A run of that request in progress does not cache the response it computed.
	/// </summary>
	/// <typeparam name="TRequest">The request's concrete type, the one its caching behavior is closed for.</typeparam>
	/// <param name="cacheKey">The request's <see cref="ICacheableRequest.CacheKey"/>.</param>
	/// <param name="scope">The request's <see cref="ICacheableRequest.CacheScope"/>.</param>
	/// <exception cref="ArgumentNullException"><paramref name="cacheKey"/> is <see langword="null"/>.</exception>
	void Remove<TRequest>(string cacheKey, string? scope = null)
		where TRequest : class, ICacheableRequest;
}

/// <summary>
/// The cache the caching behaviors share: the entries, in <see cref="IMemoryCache"/>, and the runs in progress, so
/// that concurrent misses of one key run the rest of the pipeline once. A singleton registered by
/// <c>AddXCachingBehavior</c>.
/// </summary>
/// <param name="cache">The memory cache that holds the entries.</param>
public sealed class RequestCache(IMemoryCache cache) : IRequestCache
{
	private readonly IMemoryCache _cache = cache ?? throw new ArgumentNullException(nameof(cache));
	// Each run in progress, by key. A run's completion source is also its lock: the run stores its entry only while it
	// is registered, and a removal unregisters it under the same lock, so a removed run never writes the cache.
	private readonly ConcurrentDictionary<string, TaskCompletionSource<object>> _runs = new(StringComparer.Ordinal);

	/// <inheritdoc/>
	public void Remove<TRequest>(string cacheKey, string? scope = null)
		where TRequest : class, ICacheableRequest
	{
		ArgumentNullException.ThrowIfNull(cacheKey);
		string key = CacheEntries.Key<TRequest>(scope, cacheKey);

		if (_runs.TryGetValue(key, out TaskCompletionSource<object>? running))
		{
			lock (running)
			{
				_ = _runs.TryRemove(new KeyValuePair<string, TaskCompletionSource<object>>(key, running));
			}
		}

		_cache.Remove(key);
	}

	/// <summary>
	/// Returns the entry cached under <paramref name="key"/>, or the one the single run of <paramref name="run"/> for
	/// that key produces: a concurrent miss waits for the run in progress instead of starting its own, and runs it
	/// itself when the caller of the run it waited for cancelled it.
	/// </summary>
	internal async ValueTask<object> GetOrRunAsync<TState>(
		string key,
		TState state,
		Func<TState, ValueTask<(object Entry, bool Store)>> run,
		MemoryCacheEntryOptions options,
		CancellationToken cancellationToken)
	{
		while (true)
		{
			if (_cache.TryGetValue(key, out object? cached))
			{
				return cached!;
			}

			var lead = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
			TaskCompletionSource<object> running = _runs.GetOrAdd(key, lead);
			if (ReferenceEquals(running, lead))
			{
				return await LeadAsync(key, lead, state, run, options, cancellationToken).ConfigureAwait(false);
			}

			try
			{
				return await running.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
			}
			catch (OperationCanceledException)
				when (running.Task.IsCanceled && !cancellationToken.IsCancellationRequested)
			{
				// The caller of the run this miss waited for cancelled it, and the run is no longer registered: this
				// miss looks the key up again and runs it. Any other failure, a handler's own cancellation included,
				// is shared.
			}
		}
	}

	private async ValueTask<object> LeadAsync<TState>(
		string key,
		TaskCompletionSource<object> lead,
		TState state,
		Func<TState, ValueTask<(object Entry, bool Store)>> run,
		MemoryCacheEntryOptions options,
		CancellationToken cancellationToken)
	{
		var registered = new KeyValuePair<string, TaskCompletionSource<object>>(key, lead);
		try
		{
			// A run that completed between the lookup and this one cached its entry: it is not run again.
			(object entry, bool store) = _cache.TryGetValue(key, out object? cached)
				? (cached!, false)
				: await run(state).ConfigureAwait(false);

			// Unregistered before the waiters wake, so none of them finds this run again. A removal during the run
			// unregistered it already: what it computed predates the removal and is not stored.
			lock (lead)
			{
				if (store
					&& _runs.TryGetValue(key, out TaskCompletionSource<object>? current)
					&& ReferenceEquals(current, lead))
				{
					_cache.Set(key, entry, options);
				}

				_ = _runs.TryRemove(registered);
			}

			lead.SetResult(entry);
			return entry;
		}
		catch (Exception exception)
		{
			_ = _runs.TryRemove(registered);
			if (exception is OperationCanceledException && cancellationToken.IsCancellationRequested)
			{
				_ = lead.TrySetCanceled(cancellationToken);
			}
			else
			{
				_ = lead.TrySetException(exception);
				_ = lead.Task.Exception; // observed: a run nobody waited for is no unobserved task exception
			}

			throw;
		}
	}
}

/// <summary>
/// A pipeline behavior that de-duplicates void requests implementing <see cref="ICacheableRequest"/>: once a request
/// completed, a request of the same type, scope and key is skipped until the entry expires; concurrent ones run once.
/// </summary>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="ICacheableRequest"/>.</typeparam>
/// <param name="cache">The request cache.</param>
public sealed class CachingBehavior<TRequest>(RequestCache cache) :
	IPipelineBehavior<TRequest>
	where TRequest : class, IRequest, ICacheableRequest
{
	private static readonly object Done = true;
	private readonly RequestCache _cache = cache ?? throw new ArgumentNullException(nameof(cache));

	/// <inheritdoc/>
	public ValueTask HandleAsync(
		TRequest request,
		RequestHandler nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		return HandleCoreAsync(request, nextHandler, cancellationToken);
	}

	private async ValueTask HandleCoreAsync(
		TRequest request,
		RequestHandler nextHandler,
		CancellationToken cancellationToken) =>
		_ = await _cache.GetOrRunAsync(
			CacheEntries.Key(request),
			nextHandler,
			static async next =>
			{
				await next().ConfigureAwait(false);
				return (Done, true);
			},
			CacheEntries.Options(request),
			cancellationToken).ConfigureAwait(false);
}

/// <summary>
/// A pipeline behavior that caches the <typeparamref name="TResponse"/> of requests implementing
/// <see cref="ICacheableRequest"/>.
/// </summary>
/// <remarks>
/// Entries are keyed by request type, <see cref="ICacheableRequest.CacheScope"/> and
/// <see cref="ICacheableRequest.CacheKey"/>, have a size of 1 (so a cache with a
/// <see cref="MemoryCacheOptions.SizeLimit"/> accepts them), and are only written when
/// <see cref="ICacheableRequest.ShouldCache(object?)"/> allows it. Concurrent misses of one key run the rest of the
/// pipeline once and share its response or failure. A <see langword="null"/> response is cached too.
/// </remarks>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="ICacheableRequest"/>.</typeparam>
/// <typeparam name="TResponse">The type of the response returned by the request handler.</typeparam>
/// <param name="cache">The request cache.</param>
public sealed class CachingBehavior<TRequest, TResponse>(RequestCache cache) :
	IPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>, ICacheableRequest
{
	private readonly RequestCache _cache = cache ?? throw new ArgumentNullException(nameof(cache));

	/// <inheritdoc/>
	public ValueTask<TResponse> HandleAsync(
		TRequest request,
		RequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		return HandleCoreAsync(request, nextHandler, cancellationToken);
	}

	private async ValueTask<TResponse> HandleCoreAsync(
		TRequest request,
		RequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken)
	{
		object entry = await _cache.GetOrRunAsync(
			CacheEntries.Key(request),
			(Request: request, Next: nextHandler),
			static async state =>
			{
				TResponse response = await state.Next().ConfigureAwait(false);
				return (CacheEntries.Wrap(response), state.Request.ShouldCache(response));
			},
			CacheEntries.Options(request),
			cancellationToken).ConfigureAwait(false);

		return CacheEntries.Unwrap<TResponse>(entry);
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
		Key<TRequest>(request.CacheScope, request.CacheKey);

	// "{type}:{key}" without a scope, "{type}|{scope length}:{scope}:{key}" with one: a type's full name never holds
	// '|', and the length ends the scope, so no two (scope, key) pairs share a key.
	internal static string Key<TRequest>(string? scope, string cacheKey) =>
		scope is null
			? string.Concat(KeyPrefix<TRequest>.Unscoped, cacheKey)
			: string.Create(
				CultureInfo.InvariantCulture,
				$"{KeyPrefix<TRequest>.Scoped}{scope.Length}:{scope}:{cacheKey}");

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
		public static readonly string Unscoped = typeof(TRequest).FullName + ":";

		public static readonly string Scoped = typeof(TRequest).FullName + "|";
	}
}
