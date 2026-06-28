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

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers;

public static class StreamPipelineCache<TRequest, TResponse>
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
			StreamRequestHandler<TResponse> pipeline = () => handler.HandleAsync(request, ct);

			for (int i = behaviors.Length - 1; i >= 0; i--)
			{
				IStreamPipelineBehavior<TRequest, TResponse> b = behaviors[i];
				StreamRequestHandler<TResponse> next = pipeline;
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
