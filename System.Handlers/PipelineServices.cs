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
/// Resolution and pre-behavior helpers shared by the request, stream and paged stream pipelines.
/// </summary>
internal static class PipelineServices
{
	/// <summary>
	/// Resolves every registered <typeparamref name="T"/> once, in registration order.
	/// </summary>
	/// <remarks>
	/// The array is read, never reordered: a container may hand out an array it caches for the scope
	/// (Microsoft.Extensions.DependencyInjection does). Any other sequence is materialized once: resolving it a second
	/// time would build its transient services twice.
	/// </remarks>
	/// <typeparam name="T">The service type.</typeparam>
	/// <param name="provider">The provider to resolve from.</param>
	/// <returns>The services, in registration order.</returns>
	internal static T[] Resolve<T>(IServiceProvider provider)
	{
		IEnumerable<T> services = provider.GetServices<T>();

		return services as T[] ?? [.. services];
	}

	/// <summary>
	/// Resolves the behaviors, pre-behaviors and post-behaviors of one request, in the order each kind runs.
	/// </summary>
	/// <remarks>
	/// With the container's <paramref name="shapes"/>, a kind known to have no behavior is not resolved, and the order
	/// is the one computed at the first request of the pipeline kind, which keeps the shape. Without them (a provider
	/// built without <c>AddXMediator</c>), everything is resolved and ordered for this request.
	/// </remarks>
	internal static PipelineStages<TBehavior, TPre, TPost> Stages<TBehavior, TPre, TPost>(
		IServiceProvider provider,
		PipelineShapes? shapes,
		int kind,
		PipelineShape? shape)
		where TBehavior : class
		where TPre : class
		where TPost : class
	{
		TBehavior[] behaviors = shape is { Behaviors.IsEmpty: true } ? [] : Resolve<TBehavior>(provider);
		TPre[] pre = shape is { Pre.IsEmpty: true } ? [] : Resolve<TPre>(provider);
		TPost[] post = shape is { Post.IsEmpty: true } ? [] : Resolve<TPost>(provider);

		if (shape is null && shapes is null)
		{
			// Nothing is kept without the container's shapes: only a kind with two behaviors or more is ordered, and
			// the behaviors are placed around the pre-behaviors only when both are present.
			if (behaviors.Length < 2 && pre.Length < 2 && post.Length < 2 && (behaviors.Length == 0 || pre.Length == 0))
			{
				return new PipelineStages<TBehavior, TPre, TPost>(behaviors, null, 0, pre, null, post, null);
			}

			HandlerOptions current = Options(provider);
			int[]? order = PipelineStage
				.For(
					behaviors, current.BehaviorOrders, HandlerOptions.Default.BehaviorOrders, current.PreBehaviorsOrder)
				.OrderOf(behaviors, out int split);
			return new PipelineStages<TBehavior, TPre, TPost>(
				behaviors, order, split,
				pre, PipelineStage.For(pre, current.PreBehaviorOrders).OrderOf(pre, out _),
				post, PipelineStage.For(post, current.PostBehaviorOrders).OrderOf(post, out _));
		}

		if (shape is null)
		{
			HandlerOptions options = shapes!.Options;
			shape = new PipelineShape(
				PipelineStage.For(
					behaviors,
					options.BehaviorOrders,
					HandlerOptions.Default.BehaviorOrders,
					options.PreBehaviorsOrder),
				PipelineStage.For(pre, options.PreBehaviorOrders),
				PipelineStage.For(post, options.PostBehaviorOrders));
			shapes.Keep(kind, shape);
		}

		int[]? behaviorOrder = shape.Behaviors.OrderOf(behaviors, out int before);
		return new PipelineStages<TBehavior, TPre, TPost>(
			behaviors, behaviorOrder, before,
			pre, shape.Pre.OrderOf(pre, out _),
			post, shape.Post.OrderOf(post, out _));
	}

	/// <summary>
	/// Makes <paramref name="provider"/> the ambient request scope, unless it already is.
	/// </summary>
	/// <remarks>
	/// Nested and repeated dispatches in one scope find it already ambient: skipping the scope avoids an allocation and
	/// an <see cref="AsyncLocal{T}"/> write per call.
	/// </remarks>
	/// <param name="provider">The request-scoped provider.</param>
	/// <returns>The scope to dispose, or <see langword="null"/> when nothing was changed.</returns>
	internal static IDisposable? EnterScope(IServiceProvider provider) =>
		ReferenceEquals(RequestScopeAccessor.Current, provider) ? null : RequestScopeAccessor.BeginScope(provider);

	/// <summary>
	/// Runs <paramref name="step"/> with <paramref name="provider"/> ambient: one write enters the scope, the method's
	/// return ends it when the step completes synchronously (the method builder restores the caller's context), and a
	/// second write restores the previous value before an asynchronous step completes, so a continuation that does not
	/// flow the execution context does not run in it.
	/// </summary>
	/// <param name="provider">The request-scoped provider.</param>
	/// <param name="state">The state <paramref name="step"/> reads, so that it captures nothing.</param>
	/// <param name="step">The step to run.</param>
	internal static async ValueTask<TResult> InScopeAsync<TState, TResult>(
		IServiceProvider provider,
		TState state,
		Func<TState, ValueTask<TResult>> step)
	{
		IServiceProvider? previous = RequestScopeAccessor.Exchange(provider);
		ValueTask<TResult> pending = step(state);
		if (pending.IsCompletedSuccessfully)
		{
			return pending.Result;
		}

		try
		{
			return await pending.ConfigureAwait(false);
		}
		finally
		{
			_ = RequestScopeAccessor.Exchange(previous);
		}
	}

	/// <summary>Runs <paramref name="step"/> with <paramref name="provider"/> ambient, as
	/// <see cref="InScopeAsync{TState, TResult}"/> does.</summary>
	/// <param name="provider">The request-scoped provider.</param>
	/// <param name="state">The state <paramref name="step"/> reads, so that it captures nothing.</param>
	/// <param name="step">The step to run.</param>
	internal static async ValueTask InScopeAsync<TState>(
		IServiceProvider provider,
		TState state,
		Func<TState, ValueTask> step)
	{
		IServiceProvider? previous = RequestScopeAccessor.Exchange(provider);
		ValueTask pending = step(state);
		if (pending.IsCompletedSuccessfully)
		{
			return;
		}

		try
		{
			await pending.ConfigureAwait(false);
		}
		finally
		{
			_ = RequestScopeAccessor.Exchange(previous);
		}
	}

	/// <summary>Returns the registered <see cref="HandlerOptions"/>, or <see cref="HandlerOptions.Default"/>.</summary>
	/// <param name="provider">The provider to resolve from.</param>
	/// <returns>The options that order the pipeline.</returns>
	internal static HandlerOptions Options(IServiceProvider provider) =>
		provider.GetService<HandlerOptions>() ?? HandlerOptions.Default;

	/// <summary>Runs the pre-behaviors in order.</summary>
	/// <param name="stages">The request's behaviors.</param>
	/// <param name="request">The request.</param>
	/// <param name="cancellationToken">The request's cancellation token.</param>
	/// <returns>A task that completes when every pre-behavior has run.</returns>
	internal static async ValueTask RunPreBehaviorsAsync<TRequest, TBehavior, TPost>(
		PipelineStages<TBehavior, IPipelinePreBehavior<TRequest>, TPost> stages,
		TRequest request,
		CancellationToken cancellationToken)
		where TRequest : class, IRequestBase
		where TBehavior : class
		where TPost : class
	{
		for (int i = 0; i < stages.PreCount; i++)
		{
			await stages.PreAt(i).HandleAsync(request, cancellationToken).ConfigureAwait(false);
		}
	}
}
