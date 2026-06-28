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
/// Defines a contract for decorating a paged stream pipeline that produces <see cref="Collections.Generic.IAsyncPagedEnumerable{T}"/>.
/// </summary>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="IStreamPagedRequest{TResponse}"/>.</typeparam>
/// <typeparam name="TResponse">The type of items produced by the paged stream.</typeparam>
public interface IStreamPagedPipelineBehavior<in TRequest, TResponse>
	where TRequest : class, IStreamPagedRequest<TResponse>
{
	/// <summary>
	/// Handles the pipeline request and invokes the next handler in the pipeline.
	/// </summary>
	/// <param name="context">The request context to process with.</param>
	/// <param name="nextHandler">The next handler factory in the pipeline.</param>
	/// <param name="cancellationToken">A token to observe for cancellation requests.</param>
	/// <returns>An async-paged-enumerable sequence of <typeparamref name="TResponse"/> items.</returns>
	Collections.Generic.IAsyncPagedEnumerable<TResponse> HandleAsync(
		TRequest context,
		StreamPagedRequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken);
}
