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
/// Represents a dispatcher that handles a specific type of request and returns a response.
/// </summary>
public interface IRequestDispatcher
{
	/// <summary>
	/// Gets the type of request that this dispatcher can handle. This property is used to determine
	/// if the dispatcher can handle a specific request type.
	/// </summary>
	Type RequestType { get; }

	/// <summary>
	/// Dispatches a request and returns the result asynchronously.	
	/// </summary>
	/// <param name="request">The request to dispatch.</param>
	/// <param name="provider">The service provider used to resolve dependencies.</param>
	/// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
	/// <returns>A task that represents the asynchronous operation. The task result contains the dispatch result, or <see
	/// langword="null"/> if no result is produced.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the <paramref name="request"/> or <paramref name="provider"/> is null.</exception>
	ValueTask<object?> Dispatch(
		object request,
		IServiceProvider provider,
		CancellationToken cancellationToken);
}
