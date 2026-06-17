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
/// Represents a wrapper interface that avoids use of C# dynamics with query pattern and allows type inference for request handlers.
/// This interface is intended for internal use within the library to facilitate request handling without exposing dynamic types to consumers.
/// </summary>
/// <typeparam name="TResponse">The type of response.</typeparam>
public interface IRequestHandlerWrapper<TResponse>
{
	/// <summary>
	/// Handles the specified request and returns a response.	
	/// </summary>
	/// <param name="request">The request to handle.</param>
	/// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
	/// <returns>A task that represents the asynchronous operation. The task result contains the response.</returns>
	ValueTask<TResponse> HandleAsync(
		IRequest<TResponse> request,
		CancellationToken cancellationToken = default);
}
