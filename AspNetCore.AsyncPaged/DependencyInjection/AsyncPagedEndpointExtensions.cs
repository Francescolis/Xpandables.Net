/*******************************************************************************
 * Copyright (C) 2025 Kamersoft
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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides extension methods that add asynchronous paged streaming to ASP.NET Core endpoints.
/// </summary>
/// <remarks>Each method adds <see cref="AsyncPagedEndpointFilter{TResult}"/> to an endpoint, which streams an
/// <see cref="IAsyncPagedEnumerable{T}"/> returned by the endpoint as JSON. The filter resolves the
/// <see cref="IJsonSerializerContext"/> registered by <c>AddXJsonSerializerOptions</c> (Xpandables.AspNetCore.Net). The
/// services of this package (the continuation token protector and the page size limits) are registered by
/// <see cref="AsyncPagedServiceCollectionExtensions.AddXAsyncPaged"/>.</remarks>
public static class AsyncPagedEndpointExtensions
{
	/// <summary>
	/// Adds the asynchronous paged result filter to the endpoint: an <see cref="IAsyncPagedEnumerable{T}"/> the endpoint
	/// returns is streamed as JSON, its pagination in the body, and declares the response body,
	/// <see cref="AsyncPagedEnvelope{TResult}"/>, and the 400 problem details it answers for a continuation token or a page
	/// size the client got wrong, to OpenAPI.
	/// </summary>
	/// <typeparam name="TBuilder">The type of the endpoint convention builder.</typeparam>
	/// <typeparam name="TResult">The item type produced by the paged enumerable returned by the endpoint.</typeparam>
	/// <param name="builder">The endpoint convention builder to apply the filter to.</param>
	/// <returns>The builder instance with the typed asynchronous paged filter applied.</returns>
	public static TBuilder WithXAsyncPagedSupport<TBuilder, TResult>(this TBuilder builder)
		where TBuilder : IEndpointConventionBuilder
	{
		ArgumentNullException.ThrowIfNull(builder);
		builder.Add(Convention<TResult>());
		return builder;
	}

	/// <summary>
	/// Adds the asynchronous paged result filter to the route handler: an <see cref="IAsyncPagedEnumerable{T}"/> the
	/// endpoint returns is streamed as JSON, its pagination in the body, and declares the response body,
	/// <see cref="AsyncPagedEnvelope{TResult}"/>, and the 400 problem details it answers for a continuation token or a page
	/// size the client got wrong, to OpenAPI.
	/// </summary>
	/// <typeparam name="TResult">The type of items in the paged result.</typeparam>
	/// <param name="builder">The route handler builder to configure.</param>
	/// <returns>The configured route handler builder for method chaining.</returns>
	public static RouteHandlerBuilder WithXAsyncPagedSupport<TResult>(this RouteHandlerBuilder builder)
	{
		ArgumentNullException.ThrowIfNull(builder);
		builder.Add(Convention<TResult>());
		return builder;
	}

	// One convention: the filter (one per endpoint, as AddEndpointFilterFactory adds it) and the responses OpenAPI shows.
	private static Action<EndpointBuilder> Convention<TResult>() =>
		static endpoint =>
		{
			endpoint.FilterFactories.Add(FilterFactory<TResult>());
			endpoint.Metadata.Add(new ProducesResponseTypeMetadata(
				StatusCodes.Status200OK, typeof(AsyncPagedEnvelope<TResult>), ["application/json"]));
			// The filter answers a continuation token or a page size the client got wrong with 400 problem+json.
			endpoint.Metadata.Add(new ProducesResponseTypeMetadata(
				StatusCodes.Status400BadRequest, typeof(ProblemDetails), ["application/problem+json"]));
		};

	// One filter per endpoint: AddEndpointFilter<TFilter> would build one through the request's services on each request.
	// The filter itself resolves the IJsonSerializerContext from each request, so the registration's lifetime holds.
	private static Func<EndpointFilterFactoryContext, EndpointFilterDelegate, EndpointFilterDelegate> FilterFactory<TResult>() =>
		static (_, next) =>
		{
			AsyncPagedEndpointFilter<TResult> filter = new();
			return invocation => filter.InvokeAsync(invocation, next);
		};
}
