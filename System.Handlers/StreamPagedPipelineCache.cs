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
	private static readonly int Kind = PipelineShapes.Kind<IStreamPagedRequestHandler<TRequest, TResponse>>.Index;

	/// <summary>The pipeline for a caller that holds no shapes (a resolver of a container without <c>AddXMediator</c>): the
	/// container's are looked up.</summary>
	public static readonly Func<IServiceProvider, TRequest, CancellationToken, IAsyncPagedEnumerable<TResponse>> HandlerAsync =
		static (provider, request, ct) => Create(provider, provider.GetService<PipelineShapes>(), request, ct);

	/// <summary>
	/// Resolves the handler and behaviors for <typeparamref name="TRequest"/> from the provider
	/// and composes them into the returned sequence. Nothing is enumerated until the caller does.
	/// </summary>
	public static IAsyncPagedEnumerable<TResponse> Create(IServiceProvider provider, PipelineShapes? shapes, TRequest request, CancellationToken ct)
	{
		IStreamPagedRequestHandler<TRequest, TResponse> handler =
			provider.GetRequiredService<IStreamPagedRequestHandler<TRequest, TResponse>>();
		PipelineShape? shape = shapes?.Find(Kind);
		if (shape is { IsEmpty: true })
		{
			return handler.HandleAsync(request, ct);
		}

		PipelineStages<IStreamPagedPipelineBehavior<TRequest, TResponse>, IPipelinePreBehavior<TRequest>, IStreamPagedPipelinePostBehavior<TRequest, TResponse>> stages =
			PipelineServices.Stages<IStreamPagedPipelineBehavior<TRequest, TResponse>, IPipelinePreBehavior<TRequest>, IStreamPagedPipelinePostBehavior<TRequest, TResponse>>(
				provider, shapes, Kind, shape);

		return Compose(handler, stages, request, ct);
	}

	private static IAsyncPagedEnumerable<TResponse> Compose(
		IStreamPagedRequestHandler<TRequest, TResponse> handler,
		PipelineStages<IStreamPagedPipelineBehavior<TRequest, TResponse>, IPipelinePreBehavior<TRequest>, IStreamPagedPipelinePostBehavior<TRequest, TResponse>> stages,
		TRequest request,
		CancellationToken ct)
	{
		// Building the chain captures the handler, request and token in a closure per link, once per sequence.
		// With no behavior and no pre-behavior there is no chain, and the call goes straight to the handler.
		IAsyncPagedEnumerable<TResponse> result = stages.Behaviors.Length == 0 && stages.PreCount == 0
			? handler.HandleAsync(request, ct)
			: InvokeChain(handler, stages, request, ct);

		// Wrap post-behaviors (outermost first)
		for (int i = stages.PostCount - 1; i >= 0; i--)
		{
			result = stages.PostAt(i).HandleAsync(request, result, ct);
		}

		return result;
	}

	private static IAsyncPagedEnumerable<TResponse> ComposeAfterPreBehaviors(
		PipelineStages<IStreamPagedPipelineBehavior<TRequest, TResponse>, IPipelinePreBehavior<TRequest>, IStreamPagedPipelinePostBehavior<TRequest, TResponse>> stages,
		StreamPagedRequestHandler<TResponse> next,
		TRequest request,
		CancellationToken ct) =>
		AsyncPagedEnumerable.Create<TResponse>(
			async first =>
			{
				// The pre-behaviors run for the first use; cancelling either the request or that use cancels them (a
				// composition that failed is not kept: the next use runs them again).
				using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, first);
				await PipelineServices.RunPreBehaviorsAsync(stages, request, linked.Token).ConfigureAwait(false);
				return next();
			});

	/// <summary>
	/// Builds the chain, outermost first: the behaviors ordered below
	/// <see cref="HandlerOptions.PreBehaviorsOrder"/>, the pre-behaviors (run for the first use of the sequence), the
	/// other behaviors, then the handler.
	/// </summary>
	private static IAsyncPagedEnumerable<TResponse> InvokeChain(
		IStreamPagedRequestHandler<TRequest, TResponse> handler,
		PipelineStages<IStreamPagedPipelineBehavior<TRequest, TResponse>, IPipelinePreBehavior<TRequest>, IStreamPagedPipelinePostBehavior<TRequest, TResponse>> stages,
		TRequest request,
		CancellationToken ct)
	{
		StreamPagedRequestHandler<TResponse> pipeline = () => handler.HandleAsync(request, ct);

		for (int i = stages.Behaviors.Length - 1; i >= stages.Before; i--)
		{
			pipeline = Link(stages.BehaviorAt(i), pipeline, request, ct);
		}

		if (stages.PreCount > 0)
		{
			StreamPagedRequestHandler<TResponse> inner = pipeline;
			pipeline = () => ComposeAfterPreBehaviors(stages, inner, request, ct);
		}

		for (int i = stages.Before - 1; i >= 0; i--)
		{
			pipeline = Link(stages.BehaviorAt(i), pipeline, request, ct);
		}

		return pipeline();
	}

	private static StreamPagedRequestHandler<TResponse> Link(
		IStreamPagedPipelineBehavior<TRequest, TResponse> behavior,
		StreamPagedRequestHandler<TResponse> next,
		TRequest request,
		CancellationToken ct) =>
		() => behavior.HandleAsync(request, next, ct);
}
