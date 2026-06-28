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
/// Defines a mechanism for retrieving request handlers for specific types that require handling.
/// </summary>
/// <remarks>
/// Implementations of this interface provide access to request handlers that can be used to process requests
/// at runtime. This is typically used in scenarios where handler logic needs to be applied dynamically based on the
/// type of the request.
/// </remarks>
public interface IRequestProvider
{
	/// <summary>
	/// Attempts to retrieve a handler delegate for the specified request type.
	/// </summary>
	/// <param name="requestType">The type of the request for which to retrieve a handler. Cannot be null.</param>
	/// <returns>A handler delegate for the specified request type if one is available; otherwise, null.</returns>
	Delegate? TryGetHandler(Type requestType);

	/// <summary>
	/// Attempts to retrieve a handler delegate for the specified request type with a response.
	/// </summary>
	/// <param name="requestType">The type of the request for which to retrieve a handler. Cannot be null.</param>
	/// <typeparam name="TResponse">The response type produced by the handler.</typeparam>
	/// <returns>A handler delegate for the specified request type if one is available; otherwise, null.</returns>
	Delegate? TryGetHandler<TResponse>(Type requestType);

	/// <summary>
	/// Attempts to retrieve a stream handler delegate for the specified stream request type.
	/// </summary>
	/// <param name="requestType">The type of the stream request for which to retrieve a handler. Cannot be null.</param>
	/// <typeparam name="TResponse">The item type produced by the stream handler.</typeparam>
	/// <returns>A stream handler delegate for the specified request type if one is available; otherwise, null.</returns>
	Delegate? TryGetStreamHandler<TResponse>(Type requestType);

	/// <summary>
	/// Attempts to retrieve a paged stream handler delegate for the specified paged stream request type.
	/// </summary>
	/// <param name="requestType">The type of the paged stream request for which to retrieve a handler. Cannot be null.</param>
	/// <typeparam name="TResponse">The item type produced by the paged stream handler.</typeparam>
	/// <returns>A paged stream handler delegate for the specified request type if one is available; otherwise, null.</returns>
	Delegate? TryGetStreamPagedHandler<TResponse>(Type requestType);
}
