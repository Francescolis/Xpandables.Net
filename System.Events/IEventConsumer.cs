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

namespace System.Events;

/// <summary>
/// Defines a contract for consuming events of a specific type asynchronously, allowing for cancellation via a token.
/// </summary>
/// <remarks>Implementations should perform event-specific processing within the <see cref="ConsumeAsync"/> method.
/// This interface is typically used in event-driven architectures to decouple event publishing from handling
/// logic.</remarks>
/// <typeparam name="TEvent">The type of event to consume. Must implement <see cref="IEvent"/>.</typeparam>
public interface IEventConsumer<in TEvent>
	where TEvent : class, IEvent
{
	/// <summary>
	/// Consumes the specified event asynchronously, allowing for cancellation via a token.
	/// </summary>
	/// <param name="event">The event instance to be processed. Cannot be null.</param>
	/// <param name="cancellationToken">A token that can be used to request cancellation of the operation. The default value is <see
	/// cref="CancellationToken.None"/>.</param>
	/// <returns>A task that represents the asynchronous consuming operation.</returns>
	[Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "'event' is the domain term for this parameter, written @event in C#; renaming a parameter of a shipped public member breaks every caller that passes it by name.")]
	Task ConsumeAsync(TEvent @event, CancellationToken cancellationToken = default);
}
