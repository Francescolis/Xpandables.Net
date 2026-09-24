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
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Events.IntegrationEvents;

namespace System.Events.Data;

/// <summary>
/// ADO.NET implementation of <see cref="IInboxStore"/> enabling idempotent (exactly-once) consumption.
/// </summary>
/// <typeparam name="TDataEventInbox">Inbox data type.</typeparam>
/// <remarks>
/// <para>
/// This class implements the inbox pattern using raw ADO.NET (not Entity Framework Core),
/// providing idempotent event processing with exactly-once semantics.
/// </para>
/// </remarks>
[RequiresDynamicCode("Expression compilation requires dynamic code generation.")]
public sealed class InboxStore<
	[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TDataEventInbox> : IInboxStore
	where TDataEventInbox : class, IDataEventInbox
{
	private readonly IDataRepository<TDataEventInbox> _inboxRepository;
	private readonly IEventConverter<TDataEventInbox, IIntegrationEvent> _converter;

	/// <summary>
	/// Initializes a new instance of the InboxStore class.
	/// </summary>
	/// <param name="unitOfWork">The ADO.NET unit of work.</param>
	/// <param name="converterFactory">The event converter factory.</param>
	public InboxStore(IDataUnitOfWork unitOfWork, IEventConverterProvider converterFactory)
	{
		ArgumentNullException.ThrowIfNull(unitOfWork);
		ArgumentNullException.ThrowIfNull(converterFactory);

		_inboxRepository = unitOfWork.GetRepository<TDataEventInbox>();
		_converter = converterFactory.GetInboxEventConverter<TDataEventInbox>();
	}

	/// <summary>
	/// The claim duration used when the caller does not specify one.
	/// </summary>
	private static readonly TimeSpan DefaultVisibilityTimeout = TimeSpan.FromMinutes(5);

	/// <inheritdoc />
	/// <remarks>
	/// <para>
	/// Every transition to <see cref="EventStatus.PROCESSING"/> is a conditional update on the state it
	/// was read in, and only the worker whose update affected the row may process the event: two
	/// deliveries racing on the same entry can no longer both be accepted.
	/// </para>
	/// <para>
	/// An entry left in <see cref="EventStatus.PROCESSING"/> past its lease — its worker crashed or was
	/// stopped — is taken over and counts as a new attempt. It used to be reported as "processing"
	/// forever, and the delivery was then acknowledged without the consumer having run.
	/// </para>
	/// </remarks>
	public async Task<InboxReceiveResult> ReceiveAsync(
		IIntegrationEvent @event,
		string consumer,
		TimeSpan? visibilityTimeout = default,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(@event);
		ArgumentException.ThrowIfNullOrWhiteSpace(consumer);

		TimeSpan lease = visibilityTimeout ?? DefaultVisibilityTimeout;
		Guid eventId = @event.EventId;

		// Two passes at most: the second one only runs when a concurrent delivery inserted the entry
		// between our read and our insert.
		for (int pass = 0; ; pass++)
		{
			TDataEventInbox? existing = await FindAsync(eventId, consumer, cancellationToken).ConfigureAwait(false);
			DateTime now = DateTime.UtcNow;

			if (existing is null)
			{
				var claimId = Guid.NewGuid();
				TDataEventInbox entity = _converter.ConvertEventToData(@event);
				entity.SetStatus(nameof(EventStatus.PROCESSING));
				entity.Consumer = consumer;
				entity.ClaimId = claimId;
				entity.NextAttemptOn = now.Add(lease);

				try
				{
					await _inboxRepository.InsertAsync(entity, cancellationToken).ConfigureAwait(false);
					return Accepted(eventId, claimId);
				}
				catch (DbException) when (pass == 0)
				{
					// The primary key on (KeyId, Consumer) rejected a concurrent insert of the same entry:
					// read it again and follow its state.
					continue;
				}
			}

			bool due = existing.NextAttemptOn is null || existing.NextAttemptOn <= now;

			return existing.Status switch
			{
				nameof(EventStatus.PROCESSED) => new InboxReceiveResult(eventId, EventStatus.DUPLICATE),
				nameof(EventStatus.PROCESSING) or nameof(EventStatus.ONERROR) when !due =>
					new InboxReceiveResult(eventId, EventStatus.PROCESSING),
				nameof(EventStatus.PROCESSING) or nameof(EventStatus.ONERROR) =>
					await TryClaimAsync(eventId, consumer, existing.Status, now, lease, cancellationToken).ConfigureAwait(false),

				// An unrecognized status is left alone rather than overwritten.
				_ => new InboxReceiveResult(eventId, EventStatus.DUPLICATE)
			};
		}
	}

	/// <inheritdoc />
	/// <remarks>When <see cref="CompletedInboxEvent.ClaimId"/> is set, the entry is only completed if it is
	/// still held under that claim.</remarks>
	public async Task CompleteAsync(
		CancellationToken cancellationToken,
		params CompletedInboxEvent[] events)
	{
		ArgumentNullException.ThrowIfNull(events);
		ArgumentOutOfRangeException.ThrowIfEqual(events.Length, 0);

		DateTime now = DateTime.UtcNow;

		foreach (CompletedInboxEvent evt in events)
		{
			DataUpdater<TDataEventInbox> updater = DataUpdater
				.For<TDataEventInbox>()
				.SetProperty(e => e.Status, nameof(EventStatus.PROCESSED))
				.SetProperty(e => e.ErrorMessage, (string?)null)
				.SetProperty(e => e.NextAttemptOn, (DateTime?)null)
				.SetProperty(e => e.ClaimId, (Guid?)null)
				.SetProperty(e => e.UpdatedOn, now);

			await _inboxRepository
				.UpdateAsync(HeldEntry(evt.EventId, evt.Consumer, evt.ClaimId), updater, cancellationToken)
				.ConfigureAwait(false);
		}
	}

	/// <inheritdoc />
	/// <remarks>When <see cref="FailedInboxEvent.ClaimId"/> is set, the failure is only recorded if the entry
	/// is still held under that claim: a worker whose lease expired must not turn an entry another worker
	/// has since completed back into an error.</remarks>
	public async Task FailAsync(
		CancellationToken cancellationToken,
		params FailedInboxEvent[] failures)
	{
		ArgumentNullException.ThrowIfNull(failures);
		ArgumentOutOfRangeException.ThrowIfEqual(failures.Length, 0);

		DateTime now = DateTime.UtcNow;

		foreach (FailedInboxEvent failure in failures)
		{
			// Read and write under the same claim: only its holder reaches this entry, so the attempt
			// count cannot be lost to a concurrent failure.
			int nextAttempt = await ReadAttemptCountAsync(failure.EventId, failure.Consumer, failure.ClaimId, cancellationToken)
				.ConfigureAwait(false) + 1;

			DataUpdater<TDataEventInbox> updater = DataUpdater
				.For<TDataEventInbox>()
				.SetProperty(e => e.Status, nameof(EventStatus.ONERROR))
				.SetProperty(e => e.ErrorMessage, failure.Error)
				.SetProperty(e => e.AttemptCount, nextAttempt)
				.SetProperty(e => e.NextAttemptOn, now.Add(Backoff(nextAttempt)))
				.SetProperty(e => e.ClaimId, (Guid?)null)
				.SetProperty(e => e.UpdatedOn, now);

			await _inboxRepository
				.UpdateAsync(HeldEntry(failure.EventId, failure.Consumer, failure.ClaimId), updater, cancellationToken)
				.ConfigureAwait(false);
		}
	}

	private static InboxReceiveResult Accepted(Guid eventId, Guid claimId) =>
		new(eventId, EventStatus.ACCEPTED) { ClaimId = claimId };

	private static TimeSpan Backoff(int attempt) => TimeSpan.FromSeconds(attempt switch
	{
		< 2 => 20,
		2 => 40,
		3 => 80,
		4 => 160,
		_ => 320
	});

	private async Task<TDataEventInbox?> FindAsync(Guid eventId, string consumer, CancellationToken cancellationToken)
	{
		DataQuery<TDataEventInbox, TDataEventInbox> query = DataQuery
			.For<TDataEventInbox>()
			.Where(e => e.KeyId == eventId && e.Consumer == consumer)
			.Take(1)
			.Build();

		return await _inboxRepository
			.QueryFirstOrDefaultAsync(query, cancellationToken)
			.ConfigureAwait(false);
	}

	private async Task<int> ReadAttemptCountAsync(Guid eventId, string consumer, Guid? claimId, CancellationToken cancellationToken)
	{
		DataQuery<TDataEventInbox, int> query = claimId is { } claim
			? DataQuery.For<TDataEventInbox>()
				.Where(e => e.KeyId == eventId && e.Consumer == consumer && e.ClaimId == claim)
				.Take(1)
				.Select(e => e.AttemptCount)
			: DataQuery.For<TDataEventInbox>()
				.Where(e => e.KeyId == eventId && e.Consumer == consumer)
				.Take(1)
				.Select(e => e.AttemptCount);

		return await _inboxRepository
			.QueryFirstOrDefaultAsync(query, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <summary>
	/// Moves a due entry to <see cref="EventStatus.PROCESSING"/> under a new claim, provided it is still in
	/// the state it was read in. Exactly one of several concurrent deliveries succeeds; the others are told
	/// to come back later.
	/// </summary>
	private async Task<InboxReceiveResult> TryClaimAsync(
		Guid eventId,
		string consumer,
		string observedStatus,
		DateTime now,
		TimeSpan lease,
		CancellationToken cancellationToken)
	{
		var claimId = Guid.NewGuid();

		DataQuery<TDataEventInbox, TDataEventInbox> stillDue = DataQuery
			.For<TDataEventInbox>()
			.Where(e => e.KeyId == eventId
				&& e.Consumer == consumer
				&& e.Status == observedStatus
				&& (e.NextAttemptOn == null || e.NextAttemptOn <= now))
			.Build();

		DataUpdater<TDataEventInbox> updater = DataUpdater
			.For<TDataEventInbox>()
			.SetProperty(e => e.Status, nameof(EventStatus.PROCESSING))
			.SetProperty(e => e.ErrorMessage, (string?)null)
			.SetProperty(e => e.ClaimId, claimId)
			.SetProperty(e => e.NextAttemptOn, now.Add(lease))
			.SetProperty(e => e.UpdatedOn, now);

		// Taking over an expired PROCESSING claim is a new attempt: its worker crashed or was stopped, and
		// counting it keeps an event that brings the process down from being retried without end.
		if (observedStatus == nameof(EventStatus.PROCESSING))
		{
			_ = updater.SetProperty(e => e.AttemptCount, e => e.AttemptCount + 1);
		}

		int affected = await _inboxRepository
			.UpdateAsync(stillDue, updater, cancellationToken)
			.ConfigureAwait(false);

		return affected == 1
			? Accepted(eventId, claimId)
			: new InboxReceiveResult(eventId, EventStatus.PROCESSING);
	}

	/// <summary>
	/// The entry for (<paramref name="eventId"/>, <paramref name="consumer"/>), restricted to the given
	/// claim when there is one.
	/// </summary>
	private static DataQuery<TDataEventInbox, TDataEventInbox> HeldEntry(Guid eventId, string consumer, Guid? claimId) =>
		claimId is { } claim
			? DataQuery.For<TDataEventInbox>()
				.Where(e => e.KeyId == eventId && e.Consumer == consumer && e.ClaimId == claim)
				.Build()
			: DataQuery.For<TDataEventInbox>()
				.Where(e => e.KeyId == eventId && e.Consumer == consumer)
				.Build();
}
