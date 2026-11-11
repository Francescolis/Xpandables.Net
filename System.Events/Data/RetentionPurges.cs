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
using System.Events.IntegrationEvents;
using System.Linq.Expressions;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace System.Events.Data;

// The rows of TDataEvent processed longer ago than the retention (on the database's clock), deleted by batches.
internal static class ProcessedRows
{
	public static async Task<int> PurgeAsync<TDataEvent>(IDataUnitOfWork unitOfWork, TimeSpan? retention, int batchSize, CancellationToken cancellationToken)
		where TDataEvent : class, IDataEvent
	{
		if (retention is not { } keep)
		{
			return 0;
		}

		double back = -keep.TotalSeconds;
		Expression<Func<TDataEvent, bool>> due = e => e.Status == nameof(EventStatus.PROCESSED)
			&& e.UpdatedOn != null
			&& e.UpdatedOn < DataFunctions.UtcNow().AddSeconds(back);
		IDataRepository<TDataEvent> repository = unitOfWork.GetRepository<TDataEvent>();

		var ids = new List<Guid>(batchSize);
		await foreach (Guid id in repository
			.QueryAsync(DataQuery.For<TDataEvent>().Where(due).OrderBy(e => e.Sequence).Take(batchSize).Select(e => e.KeyId), cancellationToken)
			.ConfigureAwait(false))
		{
			ids.Add(id);
		}

		if (ids.Count > 0)
		{
			_ = await repository
				.DeleteAsync(DataQuery.For<TDataEvent>().Where(e => ids.Contains(e.KeyId)).Where(due).Build(), cancellationToken)
				.ConfigureAwait(false);
		}

		return ids.Count;
	}
}

/// <summary>Deletes the delivered outbox events kept longer than <see cref="EventRetentionOptions.OutboxProcessed"/>.</summary>
internal sealed class ProcessedOutboxPurge(
	[FromKeyedServices(EventStoreServiceKeys.UnitOfWork)] IDataUnitOfWork unitOfWork,
	IOptionsMonitor<EventRetentionOptions> options) : IRetentionPurge
{
	public string Name => "delivered outbox events";

	public Task<int> PurgeAsync(int batchSize, CancellationToken cancellationToken = default) =>
		ProcessedRows.PurgeAsync<DataEventOutbox>(unitOfWork, options.CurrentValue.OutboxProcessed, batchSize, cancellationToken);
}

/// <summary>Deletes the processed inbox receipts kept longer than <see cref="EventRetentionOptions.InboxProcessed"/>.</summary>
internal sealed class ProcessedInboxPurge(
	[FromKeyedServices(EventStoreServiceKeys.UnitOfWork)] IDataUnitOfWork unitOfWork,
	IOptionsMonitor<EventRetentionOptions> options) : IRetentionPurge
{
	public string Name => "processed inbox receipts";

	public Task<int> PurgeAsync(int batchSize, CancellationToken cancellationToken = default) =>
		ProcessedRows.PurgeAsync<DataEventInbox>(unitOfWork, options.CurrentValue.InboxProcessed, batchSize, cancellationToken);
}

/// <summary>Deletes the subscription dead letters kept longer than <see cref="EventRetentionOptions.SubscriptionDeadLetters"/>.</summary>
internal sealed class SubscriptionDeadLetterPurge(
	[FromKeyedServices(EventStoreServiceKeys.UnitOfWork)] IDataUnitOfWork unitOfWork,
	IOptionsMonitor<EventRetentionOptions> options) : IRetentionPurge
{
	public string Name => "subscription dead letters";

	public async Task<int> PurgeAsync(int batchSize, CancellationToken cancellationToken = default)
	{
		if (options.CurrentValue.SubscriptionDeadLetters is not { } keep)
		{
			return 0;
		}

		double back = -keep.TotalSeconds;
		IDataRepository<DataEventSubscriptionDeadLetter> repository = unitOfWork.GetRepository<DataEventSubscriptionDeadLetter>();
		Expression<Func<DataEventSubscriptionDeadLetter, bool>> due = e => e.CreatedOn < DataFunctions.UtcNow().AddSeconds(back);

		// The key is (SubscriptionName, EventId): the batch is read by event, and the due dead letters of those events are
		// deleted, whichever subscription skipped them.
		var eventIds = new HashSet<Guid>();
		int read = 0;
		await foreach (Guid eventId in repository
			.QueryAsync(DataQuery.For<DataEventSubscriptionDeadLetter>().Where(due).OrderBy(e => e.CreatedOn).Take(batchSize).Select(e => e.EventId), cancellationToken)
			.ConfigureAwait(false))
		{
			read++;
			_ = eventIds.Add(eventId);
		}

		if (eventIds.Count > 0)
		{
			List<Guid> batch = [.. eventIds];
			_ = await repository
				.DeleteAsync(DataQuery.For<DataEventSubscriptionDeadLetter>().Where(e => batch.Contains(e.EventId)).Where(due).Build(), cancellationToken)
				.ConfigureAwait(false);
		}

		return read;
	}
}
