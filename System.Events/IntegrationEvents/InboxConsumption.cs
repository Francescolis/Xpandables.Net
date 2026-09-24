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
/// Marks that integration events are consumed through the inbox by consumers implementing
/// <see cref="IInboxConsumer"/>. Registered by <c>AddXEventConsumerInboxBehavior</c>.
/// </summary>
internal sealed class InboxConsumptionMarker;

/// <summary>
/// Runs one consumer of an integration event through the inbox: exactly-once per (event, consumer).
/// </summary>
/// <remarks>
/// Shared by <see cref="InboxEventConsumerBehavior{TEvent, TEventConsumer}"/> and by the consumer
/// wrapper that dispatches events, which applies it to every <see cref="IInboxConsumer"/> it resolves.
/// Applying it at dispatch, rather than by rewriting service registrations, is what makes it independent
/// of registration order: the registrations were rewritten only for the consumers registered before
/// <c>AddXEventConsumerInboxBehavior</c> was called, and consumers registered after it silently had no
/// inbox at all.
/// </remarks>
internal static partial class InboxConsumption
{
	/// <summary>
	/// Resolves the inbox key of a consumer: its <see cref="IInboxConsumer.Consumer"/> name, or its type
	/// name when that is empty.
	/// </summary>
	internal static string ResolveName(object consumer) =>
		consumer is IInboxConsumer { Consumer: { } name } && !string.IsNullOrWhiteSpace(name)
			? name
			: consumer.GetType().FullName ?? consumer.GetType().Name;

	/// <summary>
	/// Consumes <paramref name="event"/> with <paramref name="consumer"/> through the inbox.
	/// </summary>
	/// <exception cref="EventDeferredException">The event cannot be processed now; it must be delivered
	/// again. Reporting this case as success made the outbox mark the event processed although the
	/// consumer had not run.</exception>
	internal static async Task ConsumeAsync<TEvent>(
		IEventConsumer<TEvent> consumer,
		string consumerName,
		TEvent @event,
		IIntegrationEvent integrationEvent,
		IInboxStore inbox,
		ILogger logger,
		CancellationToken cancellationToken)
		where TEvent : class, IEvent
	{
		InboxReceiveResult received = await inbox
			.ReceiveAsync(integrationEvent, consumerName, visibilityTimeout: null, cancellationToken)
			.ConfigureAwait(false);

		if (received.Status == EventStatus.DUPLICATE)
		{
			LogDuplicateSkipped(logger, integrationEvent.EventId, consumerName);
			return;
		}

		if (received.Status != EventStatus.ACCEPTED)
		{
			LogDeferred(logger, integrationEvent.EventId, consumerName, received.Status);
			throw new EventDeferredException(integrationEvent.EventId, consumerName);
		}

		try
		{
			await consumer.ConsumeAsync(@event, cancellationToken).ConfigureAwait(false);
		}
#pragma warning disable CA1031 // Recorded in the inbox, then rethrown.
		catch (Exception exception)
#pragma warning restore CA1031
		{
			try
			{
				// CancellationToken.None: this is a compensating action. When the failure *is* the
				// cancellation, the caller's token would make it throw immediately and leave the entry
				// held until its lease expires.
				await inbox.FailAsync(
					CancellationToken.None,
					new FailedInboxEvent(integrationEvent.EventId, consumerName, exception.ToString()) { ClaimId = received.ClaimId })
					.ConfigureAwait(false);
			}
#pragma warning disable CA1031 // A failed compensation must not replace the consumer's exception.
			catch (Exception failException)
#pragma warning restore CA1031
			{
				LogFailRecordingFailed(logger, failException, integrationEvent.EventId, consumerName);
			}

			throw;
		}

		// Outside the consumer's try: a failure to record the completion is not a failure of the consumer,
		// and must not be recorded as one. The entry stays held until its lease expires, then is taken over.
		await inbox.CompleteAsync(
			cancellationToken,
			new CompletedInboxEvent(integrationEvent.EventId, consumerName) { ClaimId = received.ClaimId })
			.ConfigureAwait(false);
	}

	[LoggerMessage(Level = LogLevel.Debug, Message = "Inbox skipped event {EventId} for consumer {Consumer}: already processed")]
	private static partial void LogDuplicateSkipped(ILogger logger, Guid eventId, string consumer);

	[LoggerMessage(Level = LogLevel.Information, Message = "Inbox deferred event {EventId} for consumer {Consumer} ({Status}): it will be delivered again")]
	private static partial void LogDeferred(ILogger logger, Guid eventId, string consumer, EventStatus status);

	[LoggerMessage(Level = LogLevel.Error, Message = "Failed to record the failure of event {EventId} for consumer {Consumer} in the inbox")]
	private static partial void LogFailRecordingFailed(ILogger logger, Exception exception, Guid eventId, string consumer);
}
