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
using System.Events.DomainEvents;
using System.Text.RegularExpressions;

namespace System.Events.Domain;

/// <summary>
/// Provides an implementation of an aggregate store that loads and saves aggregates using an event store and manages
/// pending domain events.
/// </summary>
/// <remarks>This class is typically used in domain-driven design architectures to manage the persistence and
/// reconstruction of aggregates from event streams. It ensures that aggregates are loaded from their event history and
/// that uncommitted domain events are properly tracked and dispatched after saving.</remarks>
/// <typeparam name="TAggregate">The type of aggregate managed by the store. Must implement <see cref="IAggregate"/> and have a parameterless
/// constructor.</typeparam>
/// <param name="eventStore">The event store used to persist and retrieve aggregate events.</param>
/// <param name="events">The collection used to track and dispatch pending domain events after aggregates are saved.</param>
/// <param name="eventEnricher">The event enricher used to augment domain events with additional data.</param>
public sealed partial class AggregateStore<TAggregate>(
	IDomainStore eventStore,
	IPendingDomainEventsBuffer events,
	IDomainEventEnricher eventEnricher) : IAggregateStore<TAggregate>
	where TAggregate : class, IAggregate, IAggregateFactory<TAggregate>
{
	private readonly IDomainStore _eventStore = eventStore;
	private readonly IDomainEventEnricher _eventEnricher = eventEnricher;

	/// <inheritdoc />
	public async Task<TAggregate> ReadAsync(
		Guid streamId,
		CancellationToken cancellationToken = default)
	{
		ArgumentOutOfRangeException.ThrowIfEqual(streamId, Guid.Empty);

		ReadStreamRequest request = new()
		{
			StreamId = streamId,
			FromVersion = -1,
			MaxCount = int.MaxValue
		};

		List<IDomainEvent> history = await _eventStore
			.ReadStreamAsync(request, cancellationToken)
			.Select(e => e.Event)
			.OfType<IDomainEvent>()
			.ToListAsync(cancellationToken)
			.ConfigureAwait(false);

		TAggregate aggregate = TAggregate.Create(CreateArgs.Empty);

		aggregate.Replay(history);

		if (aggregate.IsEmpty)
		{
			throw new ValidationException(new ValidationResult(
				$"The {SplitTypeName(typeof(TAggregate).Name)} was not found.",
				[nameof(streamId)]), null, streamId);
		}

		return aggregate;
	}

	/// <inheritdoc />
	public async Task<AppendResult> AppendAsync(
		TAggregate aggregate,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(aggregate);

		IReadOnlyCollection<IDomainEvent> pending = aggregate.DequeueUncommittedEvents();
		if (pending.Count == 0)
		{
			return AppendResult.Empty;
		}

		IDomainEvent[] enriched = [.. pending.Select(_eventEnricher.Enrich)];

		// The aggregate.StreamVersion has already been advanced by pending.Count.
		// expectedVersion must reflect the persisted version before those events.
		long expectedVersion = aggregate.StreamVersion - pending.Count;

		AppendRequest request = new()
		{
			StreamId = aggregate.StreamId,
			Events = enriched,
			ExpectedVersion = expectedVersion
		};

		AppendResult result = await _eventStore
			.AppendToStreamAsync(request, cancellationToken)
			.ConfigureAwait(false);

		events.AddRange(enriched, aggregate.MarkEventsAsCommitted);

		return result;
	}

	internal static string SplitTypeName(string value)
	{
		ArgumentNullException.ThrowIfNull(value);

		// Regex to split on transitions: lowercase?uppercase, acronym?normal, letter?digit, digit?letter
		MatchCollection parts = TypeNameFormaterRegex().Matches(value)
						 ?? throw new InvalidOperationException("Regex failed");

		return string.Join(" ", parts);
	}

	[GeneratedRegex(@"([A-Z]+(?=$|[A-Z][a-z0-9])|[A-Z]?[a-z0-9]+)")]
	private static partial Regex TypeNameFormaterRegex();
}
