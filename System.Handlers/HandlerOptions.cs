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

namespace System.Handlers;

/// <summary>
/// Represents configuration options for handler pipeline behaviors and their execution order.
/// </summary>
public sealed record HandlerOptions
{
	/// <summary>
	/// Gets the default handler options configuration.
	/// </summary>
	/// <remarks>
	/// <para>Behaviors, for every request shape, outermost first:</para>
	/// <list type="table">
	/// <item><term>0</term><description><see cref="ExceptionBehavior{TRequest}"/>, <see cref="ExceptionBehavior{TRequest, TResponse}"/>,
	/// <see cref="StreamExceptionBehavior{TRequest, TResponse}"/>, <see cref="PagedExceptionBehavior{TRequest, TResponse}"/></description></item>
	/// <item><term>10</term><description><see cref="AuthorizationBehavior{TRequest}"/>, <see cref="AuthorizationBehavior{TRequest, TResponse}"/>,
	/// <see cref="StreamAuthorizationBehavior{TRequest, TResponse}"/>, <see cref="PagedAuthorizationBehavior{TRequest, TResponse}"/></description></item>
	/// <item><term>15</term><description>a behavior named <c>IdempotencyBehavior</c></description></item>
	/// <item><term>20</term><description>a behavior named <c>ValidationBehavior</c>, <c>StreamValidationBehavior</c> or <c>PagedValidationBehavior</c></description></item>
	/// <item><term>30</term><description><see cref="CachingBehavior{TRequest}"/>, <see cref="CachingBehavior{TRequest, TResponse}"/></description></item>
	/// <item><term>35</term><description>the pre-behaviors (<see cref="PreBehaviorsOrder"/>)</description></item>
	/// <item><term>40</term><description>a behavior named <c>DataUnitOfWorkBehavior</c></description></item>
	/// </list>
	/// <para>Authorization runs before caching, so a cached response is never returned to a caller who is not
	/// authorized. Behaviors not listed run after these, in registration order, inside the unit of work. For void and
	/// response requests the handler is followed by the post-behaviors, inside every behavior; the post-behaviors of a
	/// stream wrap its sequence. No pre- or post-behavior is ordered.</para>
	/// <para>Custom options do not need to repeat these entries: a behavior that <see cref="BehaviorOrders"/> does not
	/// match keeps its order from this default.</para>
	/// </remarks>
	public static HandlerOptions Default { get; } = new()
	{
		BehaviorOrders = new List<PipelineOrder>
		{
			new() { BehaviorType = typeof(ExceptionBehavior<>), Order = 0 },
			new() { BehaviorType = typeof(ExceptionBehavior<,>), Order = 0 },
			new() { BehaviorType = typeof(StreamExceptionBehavior<,>), Order = 0 },
			new() { BehaviorType = typeof(PagedExceptionBehavior<,>), Order = 0 },
			new() { BehaviorType = typeof(AuthorizationBehavior<>), Order = 10 },
			new() { BehaviorType = typeof(AuthorizationBehavior<,>), Order = 10 },
			new() { BehaviorType = typeof(StreamAuthorizationBehavior<,>), Order = 10 },
			new() { BehaviorType = typeof(PagedAuthorizationBehavior<,>), Order = 10 },
			new() { PipelineName = "IdempotencyBehavior", Order = 15 },
			new() { PipelineName = "ValidationBehavior", Order = 20 },
			new() { PipelineName = "StreamValidationBehavior", Order = 20 },
			new() { PipelineName = "PagedValidationBehavior", Order = 20 },
			new() { BehaviorType = typeof(CachingBehavior<>), Order = 30 },
			new() { BehaviorType = typeof(CachingBehavior<,>), Order = 30 },
			new() { PipelineName = "DataUnitOfWorkBehavior", Order = 40 }
		}.AsReadOnly(),

		PostBehaviorOrders = new List<PipelineOrder>().AsReadOnly(),
		PreBehaviorOrders = new List<PipelineOrder>().AsReadOnly()
	};

	/// <summary>
	/// Gets the list of pipeline order configurations for the request processing pipeline. Each entry names a behavior (by type or by name) and its execution order; lower runs first (outermost).
	/// </summary>
	public IReadOnlyCollection<PipelineOrder> BehaviorOrders { get; init; } = [];
	/// <summary>
	/// Gets the list of pipeline order configurations for the pre-processing pipeline. Each entry names a behavior (by type or by name) and its execution order; lower runs first (outermost).
	/// </summary>
	public IReadOnlyCollection<PipelineOrder> PreBehaviorOrders { get; init; } = [];
	/// <summary>
	/// Gets the list of pipeline order configurations for the post-processing pipeline. Each entry names a behavior (by type or by name) and its execution order; lower runs first (outermost).
	/// </summary>
	public IReadOnlyCollection<PipelineOrder> PostBehaviorOrders { get; init; } = [];

	/// <summary>
	/// Gets whether the mediator makes its service provider the ambient
	/// <see cref="RequestScopeAccessor.Current"/> for the pipeline of each request, and for each step of a stream.
	/// <see langword="true"/> by default.
	/// </summary>
	/// <remarks>
	/// The ambient scope is what code in the pipeline that has no provider of its own reads, such as an event consumer
	/// resolving the request's scoped services. Entering it costs an <see cref="AsyncLocal{T}"/> write per request
	/// (and per stream step) unless the caller already has the mediator's provider as the ambient scope. An
	/// application whose pipeline never reads <see cref="RequestScopeAccessor.Current"/> sets it to
	/// <see langword="false"/>: a request then writes nothing, and a stream is the pipeline's sequence itself. The
	/// pipeline then sees whatever provider the caller has ambient, possibly another scope's or none.
	/// </remarks>
	public bool FlowRequestScope { get; init; } = true;

	/// <summary>
	/// Gets the order at which the pre-behaviors run among the behaviors: a behavior with a lower order runs before
	/// them, the others after them. 35 by default: after the caching behaviors (30) and before the unit of work (40),
	/// so a pre-behavior never runs for a caller the authorization behavior refuses, for a request the validation
	/// behavior rejects or on a cache hit, and its failure reaches the exception behavior.
	/// </summary>
	public int PreBehaviorsOrder { get; init; } = 35;

	/// <summary>
	/// Represents the execution order configuration for a pipeline.
	/// </summary>
	public sealed record PipelineOrder
	{
		/// <summary>
		/// Gets the behavior type this order applies to: a generic type definition such as
		/// <c>typeof(ExceptionBehavior&lt;,&gt;)</c>, which matches every closed form, or a closed or non-generic type.
		/// When set, it takes precedence over <see cref="PipelineName"/>.
		/// </summary>
		public Type? BehaviorType { get; init; }

		/// <summary>
		/// Gets the simple type name of the behavior this order applies to, without namespace or generic arity
		/// (<c>"ValidationBehavior"</c>). Used when <see cref="BehaviorType"/> is not set, typically for a behavior
		/// declared in an assembly this configuration cannot reference. Two behaviors with the same simple name in
		/// different namespaces both match.
		/// </summary>
		public string? PipelineName { get; init; }

		/// <summary>
		/// Gets the order of execution for this pipeline.
		/// </summary>
		public required int Order { get; init; }
	}
}
