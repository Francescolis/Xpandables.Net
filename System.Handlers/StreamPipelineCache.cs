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
/// <typeparam name="TRequest">The concrete stream request type.</typeparam>
/// <typeparam name="TResponse">The streamed item type.</typeparam>
internal static class StreamPipelineCache<TRequest, TResponse>
	where TRequest : class, IStreamRequest<TResponse>
{
	private static readonly int Kind = PipelineShapes.Kind<IStreamRequestHandler<TRequest, TResponse>>.Index;

	/// <summary>The pipeline for a caller that holds no shapes (a resolver of a container without <c>AddXMediator</c>): the
	/// container's are looked up.</summary>
	public static readonly Func<IServiceProvider, TRequest, CancellationToken, IAsyncEnumerable<TResponse>> HandlerAsync =
		static (provider, request, ct) => Create(provider, provider.GetService<PipelineShapes>(), request, ct);

	/// <summary>
	/// Resolves the handler and behaviors for <typeparamref name="TRequest"/> from the provider
	/// and composes them into the returned sequence. Nothing is enumerated until the caller does.
	/// </summary>
	public static IAsyncEnumerable<TResponse> Create(IServiceProvider provider, PipelineShapes? shapes, TRequest request, CancellationToken ct)
	{
		IStreamRequestHandler<TRequest, TResponse> handler =
			provider.GetRequiredService<IStreamRequestHandler<TRequest, TResponse>>();
		PipelineShape? shape = shapes?.Find(Kind);
		if (shape is { IsEmpty: true })
		{
			return handler.HandleAsync(request, ct);
		}

		PipelineStages<IStreamPipelineBehavior<TRequest, TResponse>, IPipelinePreBehavior<TRequest>, IStreamPipelinePostBehavior<TRequest, TResponse>> stages =
			PipelineServices.Stages<IStreamPipelineBehavior<TRequest, TResponse>, IPipelinePreBehavior<TRequest>, IStreamPipelinePostBehavior<TRequest, TResponse>>(
				provider, shapes, Kind, shape);

		return Compose(handler, stages, request, ct);
	}

	private static IAsyncEnumerable<TResponse> Compose(
		IStreamRequestHandler<TRequest, TResponse> handler,
		PipelineStages<IStreamPipelineBehavior<TRequest, TResponse>, IPipelinePreBehavior<TRequest>, IStreamPipelinePostBehavior<TRequest, TResponse>> stages,
		TRequest request,
		CancellationToken ct)
	{
		// Building the chain captures the handler, request and token in a closure per link, once per stream.
		// With no behavior and no pre-behavior there is no chain, and the call goes straight to the handler.
		IAsyncEnumerable<TResponse> result = stages.Behaviors.Length == 0 && stages.PreCount == 0
			? handler.HandleAsync(request, ct)
			: InvokeChain(handler, stages, request, ct);

		// Wrap post-behaviors (outermost first)
		for (int i = stages.PostCount - 1; i >= 0; i--)
		{
			result = stages.PostAt(i).HandleAsync(request, result, ct);
		}

		return result;
	}

	private static async IAsyncEnumerable<TResponse> ComposeAfterPreBehaviorsAsync(
		PipelineStages<IStreamPipelineBehavior<TRequest, TResponse>, IPipelinePreBehavior<TRequest>, IStreamPipelinePostBehavior<TRequest, TResponse>> stages,
		StreamRequestHandler<TResponse> next,
		TRequest request,
		[EnumeratorCancellation] CancellationToken ct)
	{
		await PipelineServices.RunPreBehaviorsAsync(stages, request, ct).ConfigureAwait(false);

		await foreach (TResponse item in next().WithCancellation(ct).ConfigureAwait(false))
		{
			yield return item;
		}
	}

	/// <summary>
	/// Builds the chain, outermost first: the behaviors ordered below
	/// <see cref="HandlerOptions.PreBehaviorsOrder"/>, the pre-behaviors (run on the first enumeration step: the sequence is
	/// returned synchronously), the other behaviors, then the handler.
	/// </summary>
	private static IAsyncEnumerable<TResponse> InvokeChain(
		IStreamRequestHandler<TRequest, TResponse> handler,
		PipelineStages<IStreamPipelineBehavior<TRequest, TResponse>, IPipelinePreBehavior<TRequest>, IStreamPipelinePostBehavior<TRequest, TResponse>> stages,
		TRequest request,
		CancellationToken ct)
	{
		StreamRequestHandler<TResponse> pipeline = () => handler.HandleAsync(request, ct);

		for (int i = stages.Behaviors.Length - 1; i >= stages.Before; i--)
		{
			pipeline = Link(stages.BehaviorAt(i), pipeline, request, ct);
		}

		if (stages.PreCount > 0)
		{
			StreamRequestHandler<TResponse> inner = pipeline;
			pipeline = () => ComposeAfterPreBehaviorsAsync(stages, inner, request, ct);
		}

		for (int i = stages.Before - 1; i >= 0; i--)
		{
			pipeline = Link(stages.BehaviorAt(i), pipeline, request, ct);
		}

		return pipeline();
	}

	private static StreamRequestHandler<TResponse> Link(
		IStreamPipelineBehavior<TRequest, TResponse> behavior,
		StreamRequestHandler<TResponse> next,
		TRequest request,
		CancellationToken ct) =>
		() => behavior.HandleAsync(request, next, ct);
}
