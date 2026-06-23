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

using System.Events.Data;
using System.Events.DomainEvents;
using System.Handlers;

namespace Microsoft.AspNetCore.Behaviors;

/// <summary>
/// Provides a pipeline decorator that ensures domain events are committed to the event store after handling a request
/// requiring event storage.
/// </summary>
/// <remarks>This decorator should be placed in the pipeline for requests that generate domain events requiring
/// persistence. After the request is handled, 
/// all pending changes are saved to the event store, and committed domain events are notified. 
/// The decorator is thread-safe and intended for use in event-driven architectures.</remarks>
/// <typeparam name="TRequest">The type of request being handled. Must implement <see cref="IRequest{TResponse}"/> and <see cref="IRequiresEventStorage"/>.</typeparam>
/// <typeparam name="TResponse">The type of response returned by the request handler.</typeparam>
public sealed class AfterCommitDomainBehavior<TRequest, TResponse>() :
	IPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>, IRequiresEventStorage
{
	/// <inheritdoc/>
	public async ValueTask<TResponse> HandleAsync(
		TRequest request,
		RequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		try
		{
			TResponse response = await nextHandler().ConfigureAwait(false);

			return response;
		}
		finally
		{
			foreach (PendingDomainEventsBatch batch in BeforeCommitDomainBehavior<TRequest, TResponse>.DomainEventCommitBuffer.Drain())
			{
				batch.OnCommitted();
			}
		}
	}
}
