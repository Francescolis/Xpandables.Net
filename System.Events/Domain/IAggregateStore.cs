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

using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;

namespace System.Events.Domain;

/// <summary>
/// Defines methods for persisting and retrieving aggregate roots in an event-sourced system.
/// </summary>
/// <remarks>Implementations of this interface are responsible for storing and loading aggregates, typically using
/// an event store or similar persistence mechanism. The interface is intended for use in domain-driven design and event
/// sourcing scenarios, where aggregates represent the consistency boundaries of the domain model.
/// <para>If you need more fine-grained control over the persistence of aggregates, consider using the <see cref="IEventStore"/> implementation.</para>
/// </remarks>
public interface IAggregateStore
{
	/// <summary>
	/// Asynchronously appends the specified aggregate to the underlying data store.
	/// </summary>
	/// <param name="aggregate">The aggregate instance to be appended. Cannot be null.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the append operation.</param>
	/// <returns>A task that represents the asynchronous append operation. The task result contains the result of the append operation.</returns>
	Task<AppendResult> AppendAsync(IAggregate aggregate, CancellationToken cancellationToken = default);

	/// <summary>
	/// Asynchronously reads the aggregate associated with the specified stream identifier.
	/// </summary>
	/// <remarks>The aggregate type must implement the <see cref="IAggregateFactory"/> interface to allow for proper
	/// initialization and reconstruction from its event history.</remarks>
	/// <param name="streamId">The unique identifier of the stream from which to read the aggregate.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous operation. The default value is <see
	/// cref="CancellationToken.None"/>.</param>
	/// <returns>A task that represents the asynchronous read operation. The task result contains the read aggregate.</returns>
	/// <exception cref="ValidationException">Thrown when the aggregate is not found.</exception>
	Task<IAggregate> ReadAsync(Guid streamId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Defines a contract for storing and retrieving aggregates of a specific type from a persistence mechanism.
/// </summary>
/// <remarks>This interface provides type-safe methods for working with aggregates, enabling implementations to
/// persist and rehydrate domain objects. It is typically used in event sourcing or domain-driven design scenarios to
/// abstract the underlying storage details.
/// <para>If you need more fine-grained control over the persistence of aggregates, consider using the <see cref="IEventStore"/> implementation.</para>
/// </remarks>
/// <typeparam name="TAggregate">The type of aggregate managed by the store. Must be a class that implements the <see cref="IAggregateFactory{TAggregate}"/> 
/// interface.</typeparam>
public interface IAggregateStore<TAggregate> : IAggregateStore
	where TAggregate : class, IAggregate, IAggregateFactory<TAggregate>
{
	/// <summary>
	/// Asynchronously saves the specified aggregate to the underlying data store.
	/// </summary>
	/// <param name="aggregate">The aggregate instance to be saved. Cannot be null.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the save operation.</param>
	/// <returns>A task that represents the asynchronous save operation. The task result contains the result of the append operation.</returns>
	Task<AppendResult> AppendAsync(TAggregate aggregate, CancellationToken cancellationToken = default);

	/// <summary>
	/// Asynchronously saves the specified aggregate to the underlying data store and enqueues the specified
	/// integration events atomically within the same transaction.
	/// </summary>
	/// <param name="aggregate">The aggregate instance to be saved. Cannot be null.</param>
	/// <param name="integrationEvents">The integration events to enqueue atomically with the aggregate append. Cannot be null.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the save operation.</param>
	/// <returns>A task that represents the asynchronous append operation. The task result contains the result of the append operation.</returns>
	Task<AppendResult> AppendAsync(TAggregate aggregate, IEnumerable<IIntegrationEvent> integrationEvents, CancellationToken cancellationToken = default);

	[EditorBrowsable(EditorBrowsableState.Never)]
	Task<AppendResult> IAggregateStore.AppendAsync(IAggregate aggregate, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(aggregate);
		if (aggregate is not TAggregate typedAggregate)
		{
			throw new InvalidOperationException($"The aggregate must be of type '{typeof(TAggregate)}'.");
		}

		return AppendAsync(typedAggregate, cancellationToken);
	}

	/// <summary>
	/// Asynchronously reads the aggregate of type <typeparamref name="TAggregate"/> associated with the specified stream identifier.
	/// </summary>
	/// <param name="streamId">The unique identifier of the stream from which to read the aggregate.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous operation. The default value is None.</param>
	/// <returns>A task that represents the asynchronous read operation. The task result contains the read aggregate of type
	/// TAggregate.</returns>
	/// <exception cref="ValidationException">Thrown when the aggregate is not found.</exception>
	/// <exception cref="EventStreamCorruptedException">The events read do not follow on from the snapshot or from version
	/// 0: a truncated stream read without a restorable snapshot (snapshots disabled, or a latest snapshot whose versions
	/// are unknown), or a stream restarted by a hard delete.</exception>
	/// <exception cref="InvalidOperationException">The latest snapshot of a truncated stream cannot be read (the inner
	/// exception says why). <see cref="EventStreamCorruptedException"/> derives from it: one handler takes both.
	/// </exception>
	new Task<TAggregate> ReadAsync(Guid streamId, CancellationToken cancellationToken = default);

	[EditorBrowsable(EditorBrowsableState.Never)]
	async Task<IAggregate> IAggregateStore.ReadAsync(Guid streamId, CancellationToken cancellationToken)
		=> await ReadAsync(streamId, cancellationToken).ConfigureAwait(false);
}
