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

public static class StreamPagedPipelineCache<TRequest, TResponse>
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
			StreamPagedRequestHandler<TResponse> pipeline = () => handler.HandleAsync(request, ct);

			for (int i = behaviors.Length - 1; i >= 0; i--)
			{
				IStreamPagedPipelineBehavior<TRequest, TResponse> b = behaviors[i];
				StreamPagedRequestHandler<TResponse> next = pipeline;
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
