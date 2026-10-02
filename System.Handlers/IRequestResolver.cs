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

using System.Diagnostics.CodeAnalysis;

namespace System.Handlers;

/// <summary>
/// Defines a mechanism for resolving request handlers for a specific request type at runtime.
/// This is used to obtain handler factory instances dynamically, often in conjunction with dependency injection
/// without relying on compile-time type information.
/// </summary>
/// <remarks>
/// Implementations of this interface allow dynamic retrieval of request handlers, typically based on
/// dependency injection or service location. This is useful in scenarios where handler logic needs to be decoupled
/// from request handling or where multiple handler implementations may exist for different request types.
/// </remarks>
public interface IRequestResolver
{
	/// <summary>
	/// Gets the type of request that this instance targets.
	/// </summary>
	Type RequestType { get; }

	/// <summary>
	/// Resolves a handler delegate using the specified service provider.
	/// </summary>
	/// <remarks>
	/// The default <see cref="IRequestProvider"/> calls it with the root provider, at each untyped dispatch. The mediator
	/// uses the delegate only when it is a <c>Func&lt;IServiceProvider, IRequest&lt;TResponse&gt;, CancellationToken,
	/// ValueTask&lt;TResponse&gt;&gt;</c> (or the stream or paged stream form) for the call's <c>TResponse</c>. The same form
	/// for another response type throws <see cref="InvalidOperationException"/> naming that type; any other delegate, or
	/// <see langword="null"/>, is treated as no handler.
	/// </remarks>
	/// <param name="serviceProvider">The service provider used to obtain the handler delegate. Cannot be null.</param>
	/// <returns>A handler delegate that processes the request for this resolver's target type.</returns>
	Delegate? Resolve(IServiceProvider serviceProvider);
}

/// <summary>
/// Defines a contract for resolving request handlers for a specific request type that returns a response.
/// </summary>
/// <remarks>
/// This interface allows for the resolution of request handlers based on a specific request and response type,
/// enabling type-specific handler dispatch logic.
/// </remarks>
/// <typeparam name="TRequest">The type of the request. Must be a class implementing <see cref="IRequest{TResponse}"/>.</typeparam>
/// <typeparam name="TResponse">The type of the response produced by the request handler.</typeparam>
public interface IRequestResolver<TRequest, TResponse> : IRequestResolver
	where TRequest : class, IRequest<TResponse>
{
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1033:Interface methods should be callable by child types", Justification = "RequestType is fixed by the type arguments; implementations never need to override it.")]
	Type IRequestResolver.RequestType => typeof(TRequest);
}

/// <summary>
/// Defines a contract for resolving stream request handlers for a specific stream request type.
/// </summary>
/// <remarks>
/// This interface allows for the resolution of stream request handlers based on a specific request and response type,
/// enabling type-specific stream handler dispatch logic.
/// </remarks>
/// <typeparam name="TRequest">The type of the stream request. Must be a class implementing <see cref="IStreamRequest{TResponse}"/>.</typeparam>
/// <typeparam name="TResponse">The type of the items produced by the stream request handler.</typeparam>
public interface IStreamRequestResolver<TRequest, TResponse> : IRequestResolver
	where TRequest : class, IStreamRequest<TResponse>
{
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1033:Interface methods should be callable by child types", Justification = "RequestType is fixed by the type arguments; implementations never need to override it.")]
	Type IRequestResolver.RequestType => typeof(TRequest);
}

/// <summary>
/// Defines a contract for resolving paged stream request handlers for a specific paged stream request type.
/// </summary>
/// <remarks>
/// This interface allows for the resolution of paged stream request handlers based on a specific request and response type,
/// enabling type-specific paged stream handler dispatch logic.
/// </remarks>
/// <typeparam name="TRequest">The type of the paged stream request. Must be a class implementing <see cref="IStreamPagedRequest{TResponse}"/>.</typeparam>
/// <typeparam name="TResponse">The type of the items produced by the paged stream request handler.</typeparam>
public interface IStreamPagedRequestResolver<TRequest, TResponse> : IRequestResolver
	where TRequest : class, IStreamPagedRequest<TResponse>
{
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1033:Interface methods should be callable by child types", Justification = "RequestType is fixed by the type arguments; implementations never need to override it.")]
	Type IRequestResolver.RequestType => typeof(TRequest);
}
