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
using System.Events.IntegrationEvents;
using System.Handlers;

namespace Microsoft.AspNetCore.Behaviors;

/// <summary>
/// Provides a pipeline decorator that ensures integration events generated during request processing are reliably
/// stored in an outbox for later dispatch.
/// </summary>
/// <remarks>This decorator should be used in scenarios where integration events must be reliably captured and
/// stored as part of the request pipeline, such as in event-driven or distributed systems. Events are drained from the
/// buffer and enqueued to the outbox only if the request is processed successfully.</remarks>
/// <typeparam name="TRequest">The type of request being processed. Must implement <see cref="IRequest{TResponse}"/> and <see cref="IRequiresEventStorage"/>.</typeparam>
/// <typeparam name="TResponse">The type of response returned by the request handler.</typeparam>
/// <param name="pending">The buffer that holds pending integration events generated during request execution.</param>
/// <param name="outbox">The outbox store used to persist integration events for reliable delivery.</param>
public sealed class EnqueueIntegrationBehavior<TRequest, TResponse>(
	IPendingIntegrationEventsBuffer pending,
	IOutboxStore outbox) :
	IPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>, IRequiresEventStorage
{
	private readonly IPendingIntegrationEventsBuffer _pending = pending;
	private readonly IOutboxStore _outbox = outbox;

	/// <inheritdoc/>    
	public async ValueTask<TResponse> HandleAsync(
		TRequest request,
		RequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		TResponse response = await nextHandler().ConfigureAwait(false);

		foreach (IIntegrationEvent @event in _pending.Drain())
		{
			await _outbox.EnqueueAsync([@event], cancellationToken).ConfigureAwait(false);
		}

		return response;
	}
}
