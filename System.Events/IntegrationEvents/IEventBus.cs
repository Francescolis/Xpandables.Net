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
/// Defines a transport abstraction for publishing <see cref="IIntegrationEvent"/> to an external bus.
/// </summary>
public interface IEventBus
{
	/// <summary>
	/// Publishes an integration event to the external messaging infrastructure.
	/// </summary>
	/// <param name="event">The integration event to publish.</param>
	/// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
	[Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "'event' is the domain term for this parameter, written @event in C#; renaming a parameter of a shipped public member breaks every caller that passes it by name.")]
	Task PublishAsync(IIntegrationEvent @event, CancellationToken cancellationToken = default);
}
