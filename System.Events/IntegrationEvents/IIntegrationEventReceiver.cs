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
namespace System.Events.IntegrationEvents;

/// <summary>
/// Receives the integration events delivered to this process: by the outbox relay when no <see cref="IEventBus"/> is
/// registered, or by a broker adapter for the messages it receives.
/// </summary>
public interface IIntegrationEventReceiver
{
	/// <summary>
	/// Resolves the event of <paramref name="envelope"/> by its name and version (the upcasters of an older version run
	/// first) and runs every consumer of its type, its base types and its interfaces; a consumer of an integration event
	/// (registered with <c>AddXIntegrationEventConsumer</c>, <c>AddXEventConsumer</c> or the generated registration) runs
	/// through the inbox, so a redelivery runs only the consumers that have not completed the event.
	/// </summary>
	/// <param name="envelope">The delivered event.</param>
	/// <param name="cancellationToken">A token to cancel the delivery.</param>
	/// <returns>A task completed when every consumer ran.</returns>
	/// <remarks>Every consumer runs, even after another failed. One failure is rethrown as it is; several are thrown together
	/// in an <see cref="AggregateException"/>. An event without consumers is delivered.</remarks>
	/// <exception cref="InboxEventDeferredException">Every consumer that did not complete deferred the event (the one with the
	/// latest <see cref="InboxEventDeferredException.RetryAfter"/> is thrown; when none tells a time, the first is, without
	/// one): deliver it again later.</exception>
	/// <exception cref="InvalidOperationException">The envelope names an event that is not an integration event.</exception>
	Task ReceiveAsync(IntegrationEventEnvelope envelope, CancellationToken cancellationToken = default);
}
