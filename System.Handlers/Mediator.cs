using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace System.Handlers;

internal sealed class Mediator(IServiceProvider provider) : IMediator
{
	public ValueTask SendAsync<TRequest>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IRequest
	{
		ArgumentNullException.ThrowIfNull(request);

		return RequestPipelineCache<TRequest>
			.HandlerAsync(provider, request, cancellationToken);
	}

	public ValueTask<TResponse> SendAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(request);

		return RequestPipelineCache<TRequest, TResponse>
			.HandlerAsync(provider, request, cancellationToken);
	}

	[RequiresDynamicCode("The convenience overload uses MakeGenericMethod to create typed pipeline calls.")]
	[RequiresUnreferencedCode("The convenience overload uses reflection to resolve request types.")]
	public ValueTask<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		return ResponseDispatcher<TResponse>.Dispatch(provider, request, cancellationToken);
	}

	public IAsyncEnumerable<TResponse> CreateStreamAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IStreamRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(request);

		return StreamPipelineCache<TRequest, TResponse>
			.HandlerAsync(provider, request, cancellationToken);
	}

	[RequiresDynamicCode("The convenience overload uses MakeGenericMethod to create typed pipeline calls.")]
	[RequiresUnreferencedCode("The convenience overload uses reflection to resolve request types.")]
	public IAsyncEnumerable<TResponse> CreateStreamAsync<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		return StreamDispatcher<TResponse>.Dispatch(provider, request, cancellationToken);
	}

	public IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IStreamPagedRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(request);

		return StreamPagedPipelineCache<TRequest, TResponse>
			.HandlerAsync(provider, request, cancellationToken);
	}

	[RequiresDynamicCode("The convenience overload uses MakeGenericMethod to create typed pipeline calls.")]
	[RequiresUnreferencedCode("The convenience overload uses reflection to resolve request types.")]
	public IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TResponse>(IStreamPagedRequest<TResponse> request, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		return PagedDispatcher<TResponse>.Dispatch(provider, request, cancellationToken);
	}

	// ---- Cached MakeGenericMethod dispatchers ----
	// These use one ConcurrentDictionary per closed generic type (per TResponse),
	// so after first call per (TRequest, TResponse) pair it's a direct delegate invocation.

	[RequiresDynamicCode("Convenience dispatch uses MakeGenericMethod to create typed pipeline calls.")]
	[RequiresUnreferencedCode("Convenience dispatch uses reflection to resolve request types.")]
	private static class ResponseDispatcher<TResponse>
	{
		private static readonly ConcurrentDictionary<Type, Func<IServiceProvider, object, CancellationToken, ValueTask<TResponse>>> _cache = new();

		public static ValueTask<TResponse> Dispatch(IServiceProvider sp, object request, CancellationToken ct)
		{
			Func<IServiceProvider, object, CancellationToken, ValueTask<TResponse>> handler =
				_cache.GetOrAdd(request.GetType(), static requestType =>
				{
					MethodInfo method = typeof(Mediator).GetMethod(
						nameof(CallResponsePipeline), BindingFlags.Static | BindingFlags.NonPublic)!;
					method = method.MakeGenericMethod(requestType, typeof(TResponse));
					return (Func<IServiceProvider, object, CancellationToken, ValueTask<TResponse>>)
						Delegate.CreateDelegate(
							typeof(Func<IServiceProvider, object, CancellationToken, ValueTask<TResponse>>), method);
				});

			return handler(sp, request, ct);
		}
	}

	[RequiresDynamicCode("Convenience dispatch uses MakeGenericMethod to create typed pipeline calls.")]
	[RequiresUnreferencedCode("Convenience dispatch uses reflection to resolve request types.")]
	private static class StreamDispatcher<TResponse>
	{
		private static readonly ConcurrentDictionary<Type, Func<IServiceProvider, object, CancellationToken, IAsyncEnumerable<TResponse>>> _cache = new();

		public static IAsyncEnumerable<TResponse> Dispatch(IServiceProvider sp, object request, CancellationToken ct)
		{
			Func<IServiceProvider, object, CancellationToken, IAsyncEnumerable<TResponse>> handler =
				_cache.GetOrAdd(request.GetType(), static requestType =>
				{
					MethodInfo method = typeof(Mediator).GetMethod(
						nameof(CallStreamPipeline), BindingFlags.Static | BindingFlags.NonPublic)!;
					method = method.MakeGenericMethod(requestType, typeof(TResponse));
					return (Func<IServiceProvider, object, CancellationToken, IAsyncEnumerable<TResponse>>)
						Delegate.CreateDelegate(
							typeof(Func<IServiceProvider, object, CancellationToken, IAsyncEnumerable<TResponse>>), method);
				});

			return handler(sp, request, ct);
		}
	}

	[RequiresDynamicCode("Convenience dispatch uses MakeGenericMethod to create typed pipeline calls.")]
	[RequiresUnreferencedCode("Convenience dispatch uses reflection to resolve request types.")]
	private static class PagedDispatcher<TResponse>
	{
		private static readonly ConcurrentDictionary<Type, Func<IServiceProvider, object, CancellationToken, IAsyncPagedEnumerable<TResponse>>> _cache = new();

		public static IAsyncPagedEnumerable<TResponse> Dispatch(IServiceProvider sp, object request, CancellationToken ct)
		{
			Func<IServiceProvider, object, CancellationToken, IAsyncPagedEnumerable<TResponse>> handler =
				_cache.GetOrAdd(request.GetType(), static requestType =>
				{
					MethodInfo method = typeof(Mediator).GetMethod(
						nameof(CallPagedPipeline), BindingFlags.Static | BindingFlags.NonPublic)!;
					method = method.MakeGenericMethod(requestType, typeof(TResponse));
					return (Func<IServiceProvider, object, CancellationToken, IAsyncPagedEnumerable<TResponse>>)
						Delegate.CreateDelegate(
							typeof(Func<IServiceProvider, object, CancellationToken, IAsyncPagedEnumerable<TResponse>>), method);
				});

			return handler(sp, request, ct);
		}
	}

	// ---- Static helper methods called via MakeGenericMethod ----

	private static ValueTask<TResponse> CallResponsePipeline<TRequest, TResponse>(IServiceProvider sp, object request, CancellationToken ct)
		where TRequest : class, IRequest<TResponse>
	{
		return RequestPipelineCache<TRequest, TResponse>.HandlerAsync(sp, (TRequest)request, ct);
	}

	private static IAsyncEnumerable<TResponse> CallStreamPipeline<TRequest, TResponse>(IServiceProvider sp, object request, CancellationToken ct)
		where TRequest : class, IStreamRequest<TResponse>
	{
		return StreamPipelineCache<TRequest, TResponse>.HandlerAsync(sp, (TRequest)request, ct);
	}

	private static IAsyncPagedEnumerable<TResponse> CallPagedPipeline<TRequest, TResponse>(IServiceProvider sp, object request, CancellationToken ct)
		where TRequest : class, IStreamPagedRequest<TResponse>
	{
		return StreamPagedPipelineCache<TRequest, TResponse>.HandlerAsync(sp, (TRequest)request, ct);
	}
}
