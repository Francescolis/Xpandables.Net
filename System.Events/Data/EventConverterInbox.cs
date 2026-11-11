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
using System.ComponentModel.DataAnnotations;
using System.Events.IntegrationEvents;

namespace System.Events.Data;

/// <summary>
/// Converts between <see cref="IIntegrationEvent"/> and <see cref="DataEventInbox"/>.
/// </summary>
/// <param name="types">The persisted names and versions of the events. Cannot be null.</param>
public sealed class EventConverterInbox(EventTypeRegistry types) : IEventConverter<DataEventInbox, IIntegrationEvent>
{
	private readonly EventTypeRegistry _types = types ?? throw new ArgumentNullException(nameof(types));

	/// <inheritdoc/>
	public DataEventInbox ConvertEventToData(IIntegrationEvent @event)
	{
		ArgumentNullException.ThrowIfNull(@event);

		try
		{
			EventTypeInfo info = _types.GetInfo(@event.GetType());
			return new DataEventInbox
			{
				KeyId = @event.EventId,
				EventName = info.Name,
				EventVersion = info.Version,
				CorrelationId = @event.CorrelationId,
				CausationId = @event.CausationId,
				Consumer = string.Empty
			};
		}
		catch (Exception exception)
			when (exception is not InvalidOperationException and not ValidationException)
		{
			throw new InvalidOperationException(
				$"Failed to convert the event {@event.GetType().Name} to data event. " +
				"See inner exception for details.",
				exception);
		}
	}

	/// <summary>Not supported: an inbox row holds the event's id, name and correlation, not its payload.</summary>
	/// <param name="entity">The inbox row.</param>
	/// <returns>Never returns.</returns>
	/// <exception cref="NotSupportedException">Always.</exception>
	public IIntegrationEvent ConvertDataToEvent(DataEventInbox entity) =>
		throw new NotSupportedException("Conversion to event is not supported.");
}
