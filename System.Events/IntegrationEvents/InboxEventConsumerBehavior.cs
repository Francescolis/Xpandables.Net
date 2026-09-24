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
using Microsoft.Extensions.Logging;

namespace System.Events.IntegrationEvents;

/// <summary>
/// Decorates integration event handlers with inbox idempotency checks.
/// </summary>
/// <typeparam name="TEvent">Integration event type.</typeparam>
/// <typeparam name="TEventConsumer">Consumer type that implements both <see cref="IEventConsumer{TEvent}"/> and <see cref="IInboxConsumer"/>.</typeparam>
public sealed class InboxEventConsumerBehavior<TEvent, TEventConsumer>(
	TEventConsumer inner,
	IInboxStore inbox,
	ILogger<InboxEventConsumerBehavior<TEvent, TEventConsumer>> logger) : IEventConsumer<TEvent>
	where TEvent : class, IIntegrationEvent
	where TEventConsumer : class, IEventConsumer<TEvent>, IInboxConsumer
{
	private readonly TEventConsumer _inner = inner ?? throw new ArgumentNullException(nameof(inner));
	private readonly IInboxStore _inbox = inbox ?? throw new ArgumentNullException(nameof(inbox));
	private readonly ILogger<InboxEventConsumerBehavior<TEvent, TEventConsumer>> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

	/// <inheritdoc />
	/// <exception cref="EventDeferredException">The event cannot be processed now and must be delivered
	/// again: another worker holds a live claim on it, or a failed attempt is waiting for its retry.</exception>
	public Task ConsumeAsync(TEvent @event, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(@event);

		return InboxConsumption.ConsumeAsync(
			_inner,
			InboxConsumption.ResolveName(_inner),
			@event,
			@event,
			_inbox,
			_logger,
			cancellationToken);
	}
}
