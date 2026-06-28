using System.Collections.Generic;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers;

internal static class StreamPipelineCache<TRequest, TResponse>
	where TRequest : class, IStreamRequest<TResponse>
{
	public static readonly Func<IServiceProvider, TRequest, CancellationToken, IAsyncEnumerable<TResponse>> HandlerAsync = Build();

	private static Func<IServiceProvider, TRequest, CancellationToken, IAsyncEnumerable<TResponse>> Build()
	{
		return static (provider, request, ct) =>
		{
			HandlerOptions options = provider.GetService<HandlerOptions>() ?? HandlerOptions.Default;

			IStreamRequestHandler<TRequest, TResponse> handler =
				provider.GetRequiredService<IStreamRequestHandler<TRequest, TResponse>>();

			IStreamPipelineBehavior<TRequest, TResponse>[] behaviors =
				provider.GetServices<IStreamPipelineBehavior<TRequest, TResponse>>() as IStreamPipelineBehavior<TRequest, TResponse>[]
					?? [.. provider.GetServices<IStreamPipelineBehavior<TRequest, TResponse>>()];

			IStreamPipelinePostBehavior<TRequest, TResponse>[] post =
				provider.GetServices<IStreamPipelinePostBehavior<TRequest, TResponse>>() as IStreamPipelinePostBehavior<TRequest, TResponse>[]
				  ?? [.. provider.GetServices<IStreamPipelinePostBehavior<TRequest, TResponse>>()];

			Array.Sort(behaviors, (a, b) =>
				GetOrder(options.BehaviorOrders, a.GetType())
				.CompareTo(GetOrder(options.BehaviorOrders, b.GetType())));

			Array.Sort(post, (a, b) =>
				GetOrder(options.PostBehaviorOrders, a.GetType())
				.CompareTo(GetOrder(options.PostBehaviorOrders, b.GetType())));

			// Build behavior chain wrapping the handler (outermost first)
			Func<IAsyncEnumerable<TResponse>> pipeline = () => handler.HandleAsync(request, ct);

			for (int i = behaviors.Length - 1; i >= 0; i--)
			{
				IStreamPipelineBehavior<TRequest, TResponse> b = behaviors[i];
				Func<IAsyncEnumerable<TResponse>> next = pipeline;
				pipeline = () => b.HandleAsync(request, next, ct);
			}

			IAsyncEnumerable<TResponse> result = pipeline();

			// Wrap post-behaviors (outermost first)
			for (int i = post.Length - 1; i >= 0; i--)
			{
				IAsyncEnumerable<TResponse> current = result;
				result = post[i].HandleAsync(request, current, ct);
			}

			return result;
		};
	}

	private static int GetOrder(
		IReadOnlyCollection<HandlerOptions.PipelineOrder> orders,
		Type type)
	{
		string name = type.Name.Split('`')[0];

		foreach (HandlerOptions.PipelineOrder o in orders)
		{
			if (o.PipelineName == name)
			{
				return o.Order;
			}
		}

		return int.MaxValue;
	}
}

internal static class StreamPagedPipelineCache<TRequest, TResponse>
	where TRequest : class, IStreamPagedRequest<TResponse>
{
	public static readonly Func<IServiceProvider, TRequest, CancellationToken, IAsyncPagedEnumerable<TResponse>> HandlerAsync = Build();

	private static Func<IServiceProvider, TRequest, CancellationToken, IAsyncPagedEnumerable<TResponse>> Build()
	{
		return static (provider, request, ct) =>
		{
			HandlerOptions options = provider.GetService<HandlerOptions>() ?? HandlerOptions.Default;

			IStreamPagedRequestHandler<TRequest, TResponse> handler =
				provider.GetRequiredService<IStreamPagedRequestHandler<TRequest, TResponse>>();

			IStreamPagedPipelineBehavior<TRequest, TResponse>[] behaviors =
				provider.GetServices<IStreamPagedPipelineBehavior<TRequest, TResponse>>() as IStreamPagedPipelineBehavior<TRequest, TResponse>[]
					?? [.. provider.GetServices<IStreamPagedPipelineBehavior<TRequest, TResponse>>()];

			IStreamPagedPipelinePostBehavior<TRequest, TResponse>[] post =
				provider.GetServices<IStreamPagedPipelinePostBehavior<TRequest, TResponse>>() as IStreamPagedPipelinePostBehavior<TRequest, TResponse>[]
				  ?? [.. provider.GetServices<IStreamPagedPipelinePostBehavior<TRequest, TResponse>>()];

			Array.Sort(behaviors, (a, b) =>
				GetOrder(options.BehaviorOrders, a.GetType())
				.CompareTo(GetOrder(options.BehaviorOrders, b.GetType())));

			Array.Sort(post, (a, b) =>
				GetOrder(options.PostBehaviorOrders, a.GetType())
				.CompareTo(GetOrder(options.PostBehaviorOrders, b.GetType())));

			// Build behavior chain wrapping the handler (outermost first)
			Func<IAsyncPagedEnumerable<TResponse>> pipeline = () => handler.HandleAsync(request, ct);

			for (int i = behaviors.Length - 1; i >= 0; i--)
			{
				IStreamPagedPipelineBehavior<TRequest, TResponse> b = behaviors[i];
				Func<IAsyncPagedEnumerable<TResponse>> next = pipeline;
				pipeline = () => b.HandleAsync(request, next, ct);
			}

			IAsyncPagedEnumerable<TResponse> result = pipeline();

			// Wrap post-behaviors (outermost first)
			for (int i = post.Length - 1; i >= 0; i--)
			{
				IAsyncPagedEnumerable<TResponse> current = result;
				result = post[i].HandleAsync(request, current, ct);
			}

			return result;
		};
	}

	private static int GetOrder(
		IReadOnlyCollection<HandlerOptions.PipelineOrder> orders,
		Type type)
	{
		string name = type.Name.Split('`')[0];

		foreach (HandlerOptions.PipelineOrder o in orders)
		{
			if (o.PipelineName == name)
			{
				return o.Order;
			}
		}

		return int.MaxValue;
	}
}
