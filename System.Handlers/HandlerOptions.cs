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
	/// <para>Includes ExceptionBehavior (order 0), AuthorizationBehavior (order 1), CachingBehavior (order 2),
	/// ValidationBehavior (order 3) and DataUnitOfWorkBehavior (order 4) as behavior orders — the last two from
	/// Xpandables.AspNetCore.Net, named here so that a request is validated before a transaction is opened — and the
	/// stream and paged counterparts of the first two at the same orders. A lower order runs further out, so an
	/// exception behavior wraps everything else.</para>
	/// <para>Authorization must run before caching: a cache hit returns without calling the rest of the
	/// pipeline, so a caching behavior placed outside the authorization behavior would hand a response
	/// cached for an authorized caller to any later caller, without checking them.</para>
	/// </remarks>
	public static HandlerOptions Default { get; } = new()
	{
		BehaviorOrders = new List<PipelineOrder>
		{
			new()
			{
				PipelineName = nameof(ExceptionBehavior<,>),
				Order = 0
			},
			new()
			{
				PipelineName = nameof(AuthorizationBehavior<,>),
				Order = 1
			},
			new()
			{
				PipelineName = nameof(CachingBehavior<,>),
				Order = 2
			},
			new()
			{
				PipelineName = "ValidationBehavior",
				Order = 3
			},
			new()
			{
				PipelineName = "DataUnitOfWorkBehavior",
				Order = 4
			},
			new()
			{
				PipelineName = nameof(StreamExceptionBehavior<,>),
				Order = 0
			},
			new()
			{
				PipelineName = nameof(PagedExceptionBehavior<,>),
				Order = 0
			},
			new()
			{
				PipelineName = nameof(StreamAuthorizationBehavior<,>),
				Order = 1
			},
			new()
			{
				PipelineName = nameof(PagedAuthorizationBehavior<,>),
				Order = 1
			}
		}.AsReadOnly(),

		PostBehaviorOrders = new List<PipelineOrder>().AsReadOnly(),
		PreBehaviorOrders = new List<PipelineOrder>().AsReadOnly()
	};

	/// <summary>
	/// Gets the list of pipeline order configurations for the request processing pipeline. Each entry specifies a pipeline's name and its execution order.
	/// </summary>
	public required IReadOnlyCollection<PipelineOrder> BehaviorOrders { get; init; } = [];
	/// <summary>
	/// Gets the list of pipeline order configurations for the pre-processing pipeline. Each entry specifies a pipeline's name and its execution order.
	/// </summary>
	public required IReadOnlyCollection<PipelineOrder> PreBehaviorOrders { get; init; } = [];
	/// <summary>
	/// Gets the list of pipeline order configurations for the post-processing pipeline. Each entry specifies a pipeline's name and its execution order.
	/// </summary>
	public required IReadOnlyCollection<PipelineOrder> PostBehaviorOrders { get; init; } = [];

	/// <summary>
	/// Represents the execution order configuration for a pipeline.
	/// </summary>
	public sealed record PipelineOrder
	{
		/// <summary>
		/// Gets the name of the pipeline.
		/// </summary>
		public required string PipelineName { get; init; }

		/// <summary>
		/// Gets the order of execution for this pipeline.
		/// </summary>
		public required int Order { get; init; }
	}
}
