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
/// Represents the next delegate to be executed on a void-returning pipeline.
/// </summary>
public delegate ValueTask RequestHandler();

/// <summary>
/// Represents the next delegate to be executed on a response-returning pipeline.
/// </summary>
/// <typeparam name="TResponse">The type of the response produced by the request.</typeparam>
public delegate ValueTask<TResponse> RequestHandler<TResponse>();

/// <summary>
/// Defines a contract for decorating a void-returning pipeline handler.
/// </summary>
/// <typeparam name="TRequest">The type of the request being handled by the pipeline.</typeparam>
public interface IPipelineBehavior<TRequest>
	where TRequest : class, IRequest
{
	/// <summary>
	/// Handles the pipeline request and invokes the next handler in the pipeline.
	/// </summary>
	/// <param name="context">The request context to process with.</param>
	/// <param name="nextHandler">The next handler in the pipeline to be executed.</param>
	/// <param name="cancellationToken">A token to observe for cancellation requests.</param>
	/// <returns>A task that represents the asynchronous operation.</returns>
	ValueTask HandleAsync(
		TRequest context,
		RequestHandler nextHandler,
		CancellationToken cancellationToken);
}

/// <summary>
/// Defines a contract for decorating a pipeline handler, allowing pre- or post-processing
/// around the execution of a request within the pipeline.
/// </summary>
/// <typeparam name="TRequest">The type of the request being handled by the pipeline, which must be a class.</typeparam>
/// <typeparam name="TResponse">The type of the response produced by the request.</typeparam>
public interface IPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>
{
	/// <summary>
	/// Handles the pipeline request and invokes the next handler in the pipeline.
	/// </summary>
	/// <param name="context">The request context to process with.</param>
	/// <param name="nextHandler">The next handler in the pipeline to be executed.</param>
	/// <param name="cancellationToken">A token to observe for cancellation requests.</param>
	/// <returns>A task that represents the asynchronous operation. The task result contains the response.</returns>
	ValueTask<TResponse> HandleAsync(
		TRequest context,
		RequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken);
}
