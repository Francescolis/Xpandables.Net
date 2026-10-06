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
/// <remarks>An event already processed by the consumer returns without running it. An event another receiver is
/// processing, one that failed and waits for its retry, and one suspended after <see cref="InboxOptions.MaxAttempts"/>
/// throw <see cref="InboxEventDeferredException"/>: the message must not be acknowledged.</remarks>
public sealed partial class InboxEventConsumerBehavior<TEvent, TEventConsumer>(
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
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A consumer failure is recorded before it is rethrown; a failing recording or completion is logged, the claim expires.")]
	public async Task ConsumeAsync(TEvent @event, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(@event);

		string consumer = _inner.Consumer;

		if (string.IsNullOrWhiteSpace(consumer))
		{
			consumer = _inner.GetType().FullName ?? _inner.GetType().Name;
		}

		InboxReceiveResult receiveResult = await _inbox.ReceiveAsync(
			@event,
			consumer,
			visibilityTimeout: null,
			cancellationToken).ConfigureAwait(false);

		if (receiveResult.Status is EventStatus.DUPLICATE)
		{
			LogInboxSkipped(_logger, @event.EventId, consumer, receiveResult.Status);
			return;
		}

		// Not processed now: returning would acknowledge the message and lose it. The exception lets the broker (or the
		// caller) deliver it again later.
		if (receiveResult.Status is not EventStatus.ACCEPTED)
		{
			LogInboxDeferred(_logger, @event.EventId, consumer, receiveResult.Status);
			throw new InboxEventDeferredException(@event.EventId, consumer, receiveResult.Status, receiveResult.RetryAfter);
		}

		try
		{
			await _inner.ConsumeAsync(@event, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			try
			{
				// CancellationToken.None: when the failure is the cancellation, the caller's token would fail the
				// recording too, leaving the row in PROCESSING until its lease expires.
				await _inbox.FailAsync(
					CancellationToken.None,
					new FailedInboxEvent(@event.EventId, consumer, exception.ToString()) { ClaimId = receiveResult.ClaimId }).ConfigureAwait(false);
			}
			catch (Exception failException)
			{
				LogInboxFailError(_logger, failException, @event.EventId, consumer);
			}

			throw;
		}

		// The consumer's side effects are done: neither a cancellation now nor a failing completion may mark the event
		// failed and run it again. As the scheduler does, a completion that fails is logged and the claim left to expire.
		try
		{
			await _inbox.CompleteAsync(
				CancellationToken.None,
				new CompletedInboxEvent(@event.EventId, consumer) { ClaimId = receiveResult.ClaimId }).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			LogInboxCompleteError(_logger, exception, @event.EventId, consumer);
		}
	}

	[LoggerMessage(Level = LogLevel.Debug, Message = "Inbox skipped handling for event {EventId} (consumer {Consumer}) with status {Status}")]
	private static partial void LogInboxSkipped(ILogger logger, Guid eventId, string consumer, EventStatus status);

	[LoggerMessage(Level = LogLevel.Debug, Message = "Inbox deferred event {EventId} (consumer {Consumer}) with status {Status}")]
	private static partial void LogInboxDeferred(ILogger logger, Guid eventId, string consumer, EventStatus status);

	[LoggerMessage(Level = LogLevel.Error, Message = "Failed to mark inbox event {EventId} as failed for consumer {Consumer}")]
	private static partial void LogInboxFailError(ILogger logger, Exception exception, Guid eventId, string consumer);

	[LoggerMessage(Level = LogLevel.Error, Message = "Failed to mark inbox event {EventId} as processed for consumer {Consumer}; its claim expires")]
	private static partial void LogInboxCompleteError(ILogger logger, Exception exception, Guid eventId, string consumer);
}
