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
	/// Resolves every registered <typeparamref name="T"/> once, as an array the caller may sort.
	/// </summary>
	/// <remarks>
	/// A container may hand out an array it caches for the scope (Microsoft.Extensions.DependencyInjection does), so an
	/// array that could be reordered is copied rather than sorted in place. Any other sequence is materialized once:
	/// resolving it a second time would build its transient services twice.
	/// </remarks>
	/// <typeparam name="T">The service type.</typeparam>
	/// <param name="provider">The provider to resolve from.</param>
	/// <returns>The services, in registration order.</returns>
	internal static T[] Resolve<T>(IServiceProvider provider)
	{
		IEnumerable<T> services = provider.GetServices<T>();

		return services is T[] array
			? array.Length > 1 ? [.. array] : array
			: [.. services];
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

	/// <summary>Returns the registered <see cref="HandlerOptions"/>, or <see cref="HandlerOptions.Default"/>.</summary>
	/// <param name="provider">The provider to resolve from.</param>
	/// <returns>The options that order the pipeline.</returns>
	internal static HandlerOptions Options(IServiceProvider provider) =>
		provider.GetService<HandlerOptions>() ?? HandlerOptions.Default;

	/// <summary>Runs the pre-behaviors in order.</summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <param name="preBehaviors">The sorted pre-behaviors.</param>
	/// <param name="request">The request.</param>
	/// <param name="cancellationToken">The request's cancellation token.</param>
	/// <returns>A task that completes when every pre-behavior has run.</returns>
	internal static async ValueTask RunPreBehaviorsAsync<TRequest>(
		IPipelinePreBehavior<TRequest>[] preBehaviors,
		TRequest request,
		CancellationToken cancellationToken)
		where TRequest : class, IRequestBase
	{
		for (int i = 0; i < preBehaviors.Length; i++)
		{
			await preBehaviors[i].HandleAsync(request, cancellationToken).ConfigureAwait(false);
		}
	}
}
