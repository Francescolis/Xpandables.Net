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
/// The pipeline of the void request <typeparamref name="TRequest"/>: pre-behaviors, behaviors around the handler, then
/// post-behaviors.
/// </summary>
/// <remarks>
/// A request whose pipeline has no behavior of any kind is the handler's own call: no state machine and no allocation.
/// Exceptions thrown synchronously, by the container or by the handler, leave the call synchronously; awaiting the
/// call observes them the same way.
/// </remarks>
/// <typeparam name="TRequest">The request type.</typeparam>
internal static class RequestPipelineCache<TRequest>
	where TRequest : class, IRequest
{
	private static readonly int Kind = PipelineShapes.Kind<IRequestHandler<TRequest>>.Index;

	/// <summary>The pipeline for a caller that holds no shapes: the container's are looked up.</summary>
	public static readonly Func<IServiceProvider, TRequest, CancellationToken, ValueTask> HandlerAsync =
		static (provider, request, cancellationToken) =>
			SendAsync(provider, provider.GetService<PipelineShapes>(), request, cancellationToken);

	/// <summary>Runs the pipeline of <paramref name="request"/>.</summary>
	public static ValueTask SendAsync(
		IServiceProvider provider,
		PipelineShapes? shapes,
		TRequest request,
		CancellationToken cancellationToken)
	{
		IRequestHandler<TRequest> handler = provider.GetRequiredService<IRequestHandler<TRequest>>();
		PipelineShape? shape = shapes?.Find(Kind);
		if (shape is { IsEmpty: true })
		{
			return handler.HandleAsync(request, cancellationToken);
		}

		PipelineStages<IPipelineBehavior<TRequest>, IPipelinePreBehavior<TRequest>, IPipelinePostBehavior<TRequest>> stages =
			PipelineServices.Stages<IPipelineBehavior<TRequest>, IPipelinePreBehavior<TRequest>, IPipelinePostBehavior<TRequest>>(
				provider, shapes, Kind, shape);

		return stages.IsEmpty
			? handler.HandleAsync(request, cancellationToken)
			: RunAsync(handler, stages, request, cancellationToken);
	}

	private static async ValueTask RunAsync(
		IRequestHandler<TRequest> handler,
		PipelineStages<IPipelineBehavior<TRequest>, IPipelinePreBehavior<TRequest>, IPipelinePostBehavior<TRequest>> stages,
		TRequest request,
		CancellationToken cancellationToken)
	{
		for (int i = 0; i < stages.PreCount; i++)
		{
			await stages.PreAt(i).HandleAsync(request, cancellationToken).ConfigureAwait(false);
		}

		if (stages.Behaviors.Length == 0)
		{
			await handler.HandleAsync(request, cancellationToken).ConfigureAwait(false);
		}
		else
		{
			await new Chain(handler, stages.Behaviors, stages.BehaviorOrder, request, cancellationToken).RunAsync(0).ConfigureAwait(false);
		}

		for (int i = 0; i < stages.PostCount; i++)
		{
			await stages.PostAt(i).HandleAsync(request, cancellationToken).ConfigureAwait(false);
		}
	}

	/// <summary>
	/// The behaviors of one request around its handler. The next step a behavior receives is a delegate bound to this
	/// chain, created when it is handed out: one allocation per link and no closure. A behavior may call it more than
	/// once (a retry): each call runs the rest of the chain again.
	/// </summary>
	private sealed class Chain(
		IRequestHandler<TRequest> handler,
		IPipelineBehavior<TRequest>[] behaviors,
		int[]? order,
		TRequest request,
		CancellationToken cancellationToken)
	{
		public ValueTask RunAsync(int position) =>
			position == behaviors.Length
				? handler.HandleAsync(request, cancellationToken)
				: behaviors[order is null ? position : order[position]].HandleAsync(request, Next(position + 1), cancellationToken);

		// A delegate bound to a method of this chain up to the eighth position, a closure beyond.
		private RequestHandler Next(int position) => position switch
		{
			1 => Step1,
			2 => Step2,
			3 => Step3,
			4 => Step4,
			5 => Step5,
			6 => Step6,
			7 => Step7,
			8 => Step8,
			_ => () => RunAsync(position)
		};

		private ValueTask Step1() => RunAsync(1);

		private ValueTask Step2() => RunAsync(2);

		private ValueTask Step3() => RunAsync(3);

		private ValueTask Step4() => RunAsync(4);

		private ValueTask Step5() => RunAsync(5);

		private ValueTask Step6() => RunAsync(6);

		private ValueTask Step7() => RunAsync(7);

		private ValueTask Step8() => RunAsync(8);
	}
}

/// <summary>
/// The pipeline of the request <typeparamref name="TRequest"/> returning <typeparamref name="TResponse"/>:
/// pre-behaviors, behaviors around the handler, then post-behaviors, each receiving the response of the previous.
/// </summary>
/// <remarks>
/// A request whose pipeline has no behavior of any kind is the handler's own call: no state machine and no allocation.
/// Exceptions thrown synchronously, by the container or by the handler, leave the call synchronously; awaiting the
/// call observes them the same way.
/// </remarks>
/// <typeparam name="TRequest">The request type.</typeparam>
/// <typeparam name="TResponse">The response type.</typeparam>
internal static class RequestPipelineCache<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>
{
	private static readonly int Kind = PipelineShapes.Kind<IRequestHandler<TRequest, TResponse>>.Index;

	/// <summary>The pipeline for a caller that holds no shapes (the untyped dispatch): the container's are looked up.</summary>
	public static readonly Func<IServiceProvider, TRequest, CancellationToken, ValueTask<TResponse>> HandlerAsync =
		static (provider, request, cancellationToken) =>
			SendAsync(provider, provider.GetService<PipelineShapes>(), request, cancellationToken);

	/// <summary>Runs the pipeline of <paramref name="request"/>.</summary>
	public static ValueTask<TResponse> SendAsync(
		IServiceProvider provider,
		PipelineShapes? shapes,
		TRequest request,
		CancellationToken cancellationToken)
	{
		IRequestHandler<TRequest, TResponse> handler = provider.GetRequiredService<IRequestHandler<TRequest, TResponse>>();
		PipelineShape? shape = shapes?.Find(Kind);
		if (shape is { IsEmpty: true })
		{
			return handler.HandleAsync(request, cancellationToken);
		}

		PipelineStages<IPipelineBehavior<TRequest, TResponse>, IPipelinePreBehavior<TRequest>, IPipelinePostBehavior<TRequest, TResponse>> stages =
			PipelineServices.Stages<IPipelineBehavior<TRequest, TResponse>, IPipelinePreBehavior<TRequest>, IPipelinePostBehavior<TRequest, TResponse>>(
				provider, shapes, Kind, shape);

		return stages.IsEmpty
			? handler.HandleAsync(request, cancellationToken)
			: RunAsync(handler, stages, request, cancellationToken);
	}

	private static async ValueTask<TResponse> RunAsync(
		IRequestHandler<TRequest, TResponse> handler,
		PipelineStages<IPipelineBehavior<TRequest, TResponse>, IPipelinePreBehavior<TRequest>, IPipelinePostBehavior<TRequest, TResponse>> stages,
		TRequest request,
		CancellationToken cancellationToken)
	{
		for (int i = 0; i < stages.PreCount; i++)
		{
			await stages.PreAt(i).HandleAsync(request, cancellationToken).ConfigureAwait(false);
		}

		TResponse response = stages.Behaviors.Length == 0
			? await handler.HandleAsync(request, cancellationToken).ConfigureAwait(false)
			: await new Chain(handler, stages.Behaviors, stages.BehaviorOrder, request, cancellationToken).RunAsync(0).ConfigureAwait(false);

		for (int i = 0; i < stages.PostCount; i++)
		{
			response = await stages.PostAt(i).HandleAsync(request, response, cancellationToken).ConfigureAwait(false);
		}

		return response;
	}

	/// <summary>
	/// The behaviors of one request around its handler. The next step a behavior receives is a delegate bound to this
	/// chain, created when it is handed out: one allocation per link and no closure. A behavior may call it more than
	/// once (a retry): each call runs the rest of the chain again.
	/// </summary>
	private sealed class Chain(
		IRequestHandler<TRequest, TResponse> handler,
		IPipelineBehavior<TRequest, TResponse>[] behaviors,
		int[]? order,
		TRequest request,
		CancellationToken cancellationToken)
	{
		public ValueTask<TResponse> RunAsync(int position) =>
			position == behaviors.Length
				? handler.HandleAsync(request, cancellationToken)
				: behaviors[order is null ? position : order[position]].HandleAsync(request, Next(position + 1), cancellationToken);

		// A delegate bound to a method of this chain up to the eighth position, a closure beyond.
		private RequestHandler<TResponse> Next(int position) => position switch
		{
			1 => Step1,
			2 => Step2,
			3 => Step3,
			4 => Step4,
			5 => Step5,
			6 => Step6,
			7 => Step7,
			8 => Step8,
			_ => () => RunAsync(position)
		};

		private ValueTask<TResponse> Step1() => RunAsync(1);

		private ValueTask<TResponse> Step2() => RunAsync(2);

		private ValueTask<TResponse> Step3() => RunAsync(3);

		private ValueTask<TResponse> Step4() => RunAsync(4);

		private ValueTask<TResponse> Step5() => RunAsync(5);

		private ValueTask<TResponse> Step6() => RunAsync(6);

		private ValueTask<TResponse> Step7() => RunAsync(7);

		private ValueTask<TResponse> Step8() => RunAsync(8);
	}
}
