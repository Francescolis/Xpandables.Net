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

using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers;

/// <summary>
/// Dispatches a stream request through its pre-behaviors, behavior chain and post-behaviors to
/// <see cref="IStreamRequestHandler{TRequest, TResponse}"/>.
/// </summary>
/// <remarks>
/// This type is public because the source generator emits calls to it into the consuming
/// assembly. It is not part of the surface an application is expected to call directly —
/// use <see cref="IMediator"/>.
/// </remarks>
/// <typeparam name="TRequest">The concrete stream request type.</typeparam>
/// <typeparam name="TResponse">The streamed item type.</typeparam>
public static class StreamPipelineCache<TRequest, TResponse>
	where TRequest : class, IStreamRequest<TResponse>
{
	/// <summary>
	/// Resolves the handler and behaviors for <typeparamref name="TRequest"/> from the provider
	/// and composes them into the returned sequence. Nothing is enumerated until the caller does.
	/// </summary>
	public static readonly Func<IServiceProvider, TRequest, CancellationToken, IAsyncEnumerable<TResponse>> HandlerAsync = Build();

	private static Func<IServiceProvider, TRequest, CancellationToken, IAsyncEnumerable<TResponse>> Build()
	{
		return static (provider, request, ct) =>
		{
			IStreamRequestHandler<TRequest, TResponse> handler =
				provider.GetRequiredService<IStreamRequestHandler<TRequest, TResponse>>();

			IStreamPipelineBehavior<TRequest, TResponse>[] behaviors =
				PipelineOrdering.Resolve<IStreamPipelineBehavior<TRequest, TResponse>>(provider);

			IPipelinePreBehavior<TRequest>[] pre =
				PipelineOrdering.Resolve<IPipelinePreBehavior<TRequest>>(provider);

			IStreamPipelinePostBehavior<TRequest, TResponse>[] post =
				PipelineOrdering.Resolve<IStreamPipelinePostBehavior<TRequest, TResponse>>(provider);

			// Nothing can be reordered unless some kind has two or more behaviors, so the
			// options lookup is skipped entirely for the common pipeline.
			if (behaviors.Length > 1 || pre.Length > 1 || post.Length > 1)
			{
				HandlerOptions options = provider.GetService<HandlerOptions>() ?? HandlerOptions.Default;

				pre = PipelineOrdering.Order(pre, options.PreBehaviorOrders);
				behaviors = PipelineOrdering.Order(behaviors, options.BehaviorOrders);
				post = PipelineOrdering.Order(post, options.PostBehaviorOrders);
			}

			// Pre-behaviors are asynchronous and the stream is returned synchronously, so with any
			// pre-behavior the rest of the pipeline is deferred until they have all completed.
			IAsyncEnumerable<TResponse> result = pre.Length == 0
				? Compose(handler, behaviors, request, ct)
				: AfterPreBehaviorsAsync(pre, handler, behaviors, request, ct);

			// Wrap post-behaviors (outermost first)
			for (int i = post.Length - 1; i >= 0; i--)
			{
				IAsyncEnumerable<TResponse> current = result;
				result = post[i].HandleAsync(request, current, ct);
			}

			return result;
		};
	}

	/// <summary>
	/// Runs the pre-behaviors, then composes and enumerates the rest of the pipeline. Nothing after
	/// the pre-behaviors — behaviors or handler — runs if one of them fails.
	/// </summary>
	private static async IAsyncEnumerable<TResponse> AfterPreBehaviorsAsync(
		IPipelinePreBehavior<TRequest>[] pre,
		IStreamRequestHandler<TRequest, TResponse> handler,
		IStreamPipelineBehavior<TRequest, TResponse>[] behaviors,
		TRequest request,
		CancellationToken dispatchToken,
		[EnumeratorCancellation] CancellationToken enumerationToken = default)
	{
		using (PipelineCancellation.Link(dispatchToken, enumerationToken, out CancellationToken token))
		{
			for (int i = 0; i < pre.Length; i++)
			{
				await pre[i].HandleAsync(request, token).ConfigureAwait(false);
			}
		}

		await foreach (TResponse item in Compose(handler, behaviors, request, dispatchToken)
			.WithCancellation(enumerationToken)
			.ConfigureAwait(false))
		{
			yield return item;
		}
	}

	// Building the chain captures the handler, request and token in a closure per link.
	// With no behaviors there is no chain, and the call goes straight to the handler —
	// the closure lives in InvokeChain so that this path allocates none of it.
	private static IAsyncEnumerable<TResponse> Compose(
		IStreamRequestHandler<TRequest, TResponse> handler,
		IStreamPipelineBehavior<TRequest, TResponse>[] behaviors,
		TRequest request,
		CancellationToken ct) =>
		behaviors.Length == 0
			? handler.HandleAsync(request, ct)
			: InvokeChain(handler, behaviors, request, ct);

	/// <summary>Builds the behavior chain wrapping the handler, outermost first.</summary>
	private static IAsyncEnumerable<TResponse> InvokeChain(
		IStreamRequestHandler<TRequest, TResponse> handler,
		IStreamPipelineBehavior<TRequest, TResponse>[] behaviors,
		TRequest request,
		CancellationToken ct)
	{
		StreamRequestHandler<TResponse> pipeline = () => handler.HandleAsync(request, ct);

		for (int i = behaviors.Length - 1; i >= 0; i--)
		{
			IStreamPipelineBehavior<TRequest, TResponse> behavior = behaviors[i];
			StreamRequestHandler<TResponse> next = pipeline;
			pipeline = () => behavior.HandleAsync(request, next, ct);
		}

		return pipeline();
	}
}
