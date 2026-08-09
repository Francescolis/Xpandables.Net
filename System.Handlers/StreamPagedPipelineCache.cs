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

/// <summary>
/// Dispatches a paged stream request through its behavior chain and post-behaviors to
/// <see cref="IStreamPagedRequestHandler{TRequest, TResponse}"/>.
/// </summary>
/// <remarks>
/// This type is public because the source generator emits calls to it into the consuming
/// assembly. It is not part of the surface an application is expected to call directly —
/// use <see cref="IMediator"/>.
/// </remarks>
/// <typeparam name="TRequest">The concrete paged stream request type.</typeparam>
/// <typeparam name="TResponse">The streamed item type.</typeparam>
public static class StreamPagedPipelineCache<TRequest, TResponse>
	where TRequest : class, IStreamPagedRequest<TResponse>
{
	/// <summary>
	/// Resolves the handler and behaviors for <typeparamref name="TRequest"/> from the provider
	/// and composes them into the returned sequence. Nothing is enumerated until the caller does.
	/// </summary>
	public static readonly Func<IServiceProvider, TRequest, CancellationToken, IAsyncPagedEnumerable<TResponse>> HandlerAsync = Build();

	private static Func<IServiceProvider, TRequest, CancellationToken, IAsyncPagedEnumerable<TResponse>> Build()
	{
		return static (provider, request, ct) =>
		{
			IStreamPagedRequestHandler<TRequest, TResponse> handler =
				provider.GetRequiredService<IStreamPagedRequestHandler<TRequest, TResponse>>();

			IStreamPagedPipelineBehavior<TRequest, TResponse>[] behaviors =
				provider.GetServices<IStreamPagedPipelineBehavior<TRequest, TResponse>>() as IStreamPagedPipelineBehavior<TRequest, TResponse>[]
					?? [.. provider.GetServices<IStreamPagedPipelineBehavior<TRequest, TResponse>>()];

			IStreamPagedPipelinePostBehavior<TRequest, TResponse>[] post =
				provider.GetServices<IStreamPagedPipelinePostBehavior<TRequest, TResponse>>() as IStreamPagedPipelinePostBehavior<TRequest, TResponse>[]
				  ?? [.. provider.GetServices<IStreamPagedPipelinePostBehavior<TRequest, TResponse>>()];

			// Nothing can be reordered unless some kind has two or more behaviors, so the
			// options lookup is skipped entirely for the common pipeline.
			if (behaviors.Length > 1 || post.Length > 1)
			{
				HandlerOptions options = provider.GetService<HandlerOptions>() ?? HandlerOptions.Default;

				PipelineOrdering.Sort(behaviors, options.BehaviorOrders);
				PipelineOrdering.Sort(post, options.PostBehaviorOrders);
			}

			// Building the chain captures the handler, request and token in a closure per link.
			// With no behaviors there is no chain, and the call goes straight to the handler —
			// the closure lives in InvokeChain so that this path allocates none of it.
			IAsyncPagedEnumerable<TResponse> result = behaviors.Length == 0
				? handler.HandleAsync(request, ct)
				: InvokeChain(handler, behaviors, request, ct);

			// Wrap post-behaviors (outermost first)
			for (int i = post.Length - 1; i >= 0; i--)
			{
				IAsyncPagedEnumerable<TResponse> current = result;
				result = post[i].HandleAsync(request, current, ct);
			}

			return result;
		};
	}

	/// <summary>Builds the behavior chain wrapping the handler, outermost first.</summary>
	private static IAsyncPagedEnumerable<TResponse> InvokeChain(
		IStreamPagedRequestHandler<TRequest, TResponse> handler,
		IStreamPagedPipelineBehavior<TRequest, TResponse>[] behaviors,
		TRequest request,
		CancellationToken ct)
	{
		StreamPagedRequestHandler<TResponse> pipeline = () => handler.HandleAsync(request, ct);

		for (int i = behaviors.Length - 1; i >= 0; i--)
		{
			IStreamPagedPipelineBehavior<TRequest, TResponse> behavior = behaviors[i];
			StreamPagedRequestHandler<TResponse> next = pipeline;
			pipeline = () => behavior.HandleAsync(request, next, ct);
		}

		return pipeline();
	}
}
