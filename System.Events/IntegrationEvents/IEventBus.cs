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
/// Defines a transport that publishes integration events to an external bus. When one is registered
/// (<c>AddXEventBus</c>), the outbox relay publishes every claimed event to it, and to nothing else; the consuming process
/// hands the messages it receives to <see cref="IIntegrationEventReceiver"/>.
/// </summary>
public interface IEventBus
{
	/// <summary>
	/// Publishes an integration event to the external messaging infrastructure.
	/// </summary>
	/// <param name="envelope">The event as the outbox stores it: its identity, name, version, partition key, correlation and
	/// trace context, and its UTF-8 JSON payload.</param>
	/// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
	/// <returns>A task completed once the broker accepted the message; a failure (or a timeout) makes the relay retry the
	/// event.</returns>
	Task PublishAsync(IntegrationEventEnvelope envelope, CancellationToken cancellationToken = default);
}
