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

			IPipelinePreBehavior<TRequest>[] pre =
				PipelineServices.Resolve<IPipelinePreBehavior<TRequest>>(provider);

			IStreamPipelineBehavior<TRequest, TResponse>[] behaviors =
				PipelineServices.Resolve<IStreamPipelineBehavior<TRequest, TResponse>>(provider);

			IStreamPipelinePostBehavior<TRequest, TResponse>[] post =
				PipelineServices.Resolve<IStreamPipelinePostBehavior<TRequest, TResponse>>(provider);

			// Nothing can be reordered unless some kind has two or more behaviors, so the
			// options lookup is skipped entirely for the common pipeline.
			if (pre.Length > 1 || behaviors.Length > 1 || post.Length > 1)
			{
				HandlerOptions options = PipelineServices.Options(provider);

				PipelineOrdering.Sort(pre, options.PreBehaviorOrders);
				PipelineOrdering.Sort(behaviors, options.BehaviorOrders);
				PipelineOrdering.Sort(post, options.PostBehaviorOrders);
			}

			// Pre-behaviors are asynchronous and the sequence is returned synchronously, so with pre-behaviors
			// the pipeline is composed on the first enumeration step, after they have run.
			return pre.Length == 0
				? Compose(handler, behaviors, post, request, ct)
				: ComposeAfterPreBehaviorsAsync(pre, () => Compose(handler, behaviors, post, request, ct), request, ct);
		};
	}

	private static IAsyncEnumerable<TResponse> Compose(
		IStreamRequestHandler<TRequest, TResponse> handler,
		IStreamPipelineBehavior<TRequest, TResponse>[] behaviors,
		IStreamPipelinePostBehavior<TRequest, TResponse>[] post,
		TRequest request,
		CancellationToken ct)
	{
		// Building the chain captures the handler, request and token in a closure per link.
		// With no behaviors there is no chain, and the call goes straight to the handler —
		// the closure lives in InvokeChain so that this path allocates none of it.
		IAsyncEnumerable<TResponse> result = behaviors.Length == 0
			? handler.HandleAsync(request, ct)
			: InvokeChain(handler, behaviors, request, ct);

		// Wrap post-behaviors (outermost first)
		for (int i = post.Length - 1; i >= 0; i--)
		{
			result = post[i].HandleAsync(request, result, ct);
		}

		return result;
	}

	private static async IAsyncEnumerable<TResponse> ComposeAfterPreBehaviorsAsync(
		IPipelinePreBehavior<TRequest>[] pre,
		Func<IAsyncEnumerable<TResponse>> compose,
		TRequest request,
		[EnumeratorCancellation] CancellationToken ct)
	{
		await PipelineServices.RunPreBehaviorsAsync(pre, request, ct).ConfigureAwait(false);

		await foreach (TResponse item in compose().WithCancellation(ct).ConfigureAwait(false))
		{
			yield return item;
		}
	}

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
