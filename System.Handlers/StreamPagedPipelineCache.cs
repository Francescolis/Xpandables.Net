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
/// Dispatches a paged stream request through its pre-behaviors, behavior chain and post-behaviors to
/// <see cref="IStreamPagedRequestHandler{TRequest, TResponse}"/>.
/// </summary>
/// <typeparam name="TRequest">The concrete paged stream request type.</typeparam>
/// <typeparam name="TResponse">The streamed item type.</typeparam>
internal static class StreamPagedPipelineCache<TRequest, TResponse>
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

			IPipelinePreBehavior<TRequest>[] pre =
				PipelineServices.Resolve<IPipelinePreBehavior<TRequest>>(provider);

			IStreamPagedPipelineBehavior<TRequest, TResponse>[] behaviors =
				PipelineServices.Resolve<IStreamPagedPipelineBehavior<TRequest, TResponse>>(provider);

			IStreamPagedPipelinePostBehavior<TRequest, TResponse>[] post =
				PipelineServices.Resolve<IStreamPagedPipelinePostBehavior<TRequest, TResponse>>(provider);

			// Nothing can be reordered unless some kind has two or more behaviors, so the
			// options lookup is skipped entirely for the common pipeline.
			if (pre.Length > 1 || behaviors.Length > 1 || post.Length > 1)
			{
				HandlerOptions options = PipelineServices.Options(provider);

				PipelineOrdering.Sort(pre, options.PreBehaviorOrders);
				PipelineOrdering.Sort(behaviors, options.BehaviorOrders, HandlerOptions.Default.BehaviorOrders);
				PipelineOrdering.Sort(post, options.PostBehaviorOrders);
			}

			// Pre-behaviors are asynchronous and the sequence is returned synchronously, so with pre-behaviors
			// the pipeline is composed on the first enumeration step or pagination request, after they have run.
			return pre.Length == 0
				? Compose(handler, behaviors, post, request, ct)
				: ComposeAfterPreBehaviors(pre, () => Compose(handler, behaviors, post, request, ct), request, ct);
		};
	}

	private static IAsyncPagedEnumerable<TResponse> Compose(
		IStreamPagedRequestHandler<TRequest, TResponse> handler,
		IStreamPagedPipelineBehavior<TRequest, TResponse>[] behaviors,
		IStreamPagedPipelinePostBehavior<TRequest, TResponse>[] post,
		TRequest request,
		CancellationToken ct)
	{
		// Building the chain captures the handler, request and token in a closure per link.
		// With no behaviors there is no chain, and the call goes straight to the handler —
		// the closure lives in InvokeChain so that this path allocates none of it.
		IAsyncPagedEnumerable<TResponse> result = behaviors.Length == 0
			? handler.HandleAsync(request, ct)
			: InvokeChain(handler, behaviors, request, ct);

		// Wrap post-behaviors (outermost first)
		for (int i = post.Length - 1; i >= 0; i--)
		{
			result = post[i].HandleAsync(request, result, ct);
		}

		return result;
	}

	private static IAsyncPagedEnumerable<TResponse> ComposeAfterPreBehaviors(
		IPipelinePreBehavior<TRequest>[] pre,
		Func<IAsyncPagedEnumerable<TResponse>> compose,
		TRequest request,
		CancellationToken ct) =>
		AsyncPagedEnumerable.Create<TResponse>(
			async first =>
			{
				// The pre-behaviors run for the first use; cancelling either the request or that use cancels them (a
				// composition that failed is not kept: the next use runs them again).
				using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, first);
				await PipelineServices.RunPreBehaviorsAsync(pre, request, linked.Token).ConfigureAwait(false);
				return compose();
			},
			PaginationStrategy.None);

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
