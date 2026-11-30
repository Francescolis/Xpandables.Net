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
using System.Events;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

namespace System.Sagas.Data;

/// <summary>
/// The ADO.NET saga store over Xpandables.Data (SQL Server, PostgreSQL, SQLite): every write joins the transaction of the
/// events unit of work (<see cref="EventStoreServiceKeys.UnitOfWork"/>), with the outbox and the inbox.
/// </summary>
public sealed class SagaStore : ISagaStore
{
	private static readonly string[] ActiveStatuses = [nameof(SagaStatus.Running), nameof(SagaStatus.Compensating), nameof(SagaStatus.Failed)];

	private readonly IDataRepository<DataSagaInstance> _instances;
	private readonly IDataRepository<DataSagaCorrelation> _correlations;
	private readonly IDataRepository<DataSagaHistory> _history;

	/// <summary>Initializes the store.</summary>
	/// <param name="unitOfWork">The events unit of work.</param>
	public SagaStore([FromKeyedServices(EventStoreServiceKeys.UnitOfWork)] IDataUnitOfWork unitOfWork)
	{
		ArgumentNullException.ThrowIfNull(unitOfWork);
		_instances = unitOfWork.GetRepository<DataSagaInstance>();
		_correlations = unitOfWork.GetRepository<DataSagaCorrelation>();
		_history = unitOfWork.GetRepository<DataSagaHistory>();
	}

	/// <inheritdoc/>
	public async Task<SagaLookup?> FindAsync(string sagaName, string correlationKey, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(sagaName);
		ArgumentException.ThrowIfNullOrWhiteSpace(correlationKey);

		DataSagaCorrelation? correlation = await _correlations
			.QueryFirstOrDefaultAsync(
				DataQuery.For<DataSagaCorrelation>().Where(row => row.SagaName == sagaName && row.CorrelationKey == correlationKey).Build(),
				cancellationToken)
			.ConfigureAwait(false);
		if (correlation is null)
		{
			return null;
		}

		SagaInstance? instance = await GetAsync(correlation.SagaId, cancellationToken).ConfigureAwait(false);
		return instance is null ? null : new SagaLookup(instance, correlation.Step);
	}

	/// <inheritdoc/>
	public async Task<SagaInstance?> GetAsync(Guid sagaId, CancellationToken cancellationToken = default)
	{
		DataSagaInstance? row = await _instances
			.QueryFirstOrDefaultAsync(DataQuery.For<DataSagaInstance>().Where(row => row.KeyId == sagaId).Build(), cancellationToken)
			.ConfigureAwait(false);
		return row is null ? null : ToInstance(row);
	}

	/// <inheritdoc/>
	public async Task InsertAsync(SagaWrite write, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(write);
		SagaInstance instance = write.Instance;

		// The keys first: a key taken by a concurrent start fails before the instance is written.
		await InsertKeysAsync(instance, write.NewKeys, cancellationToken).ConfigureAwait(false);
		_ = await _instances.InsertAsync(ToRow(instance), cancellationToken).ConfigureAwait(false);
		await AppendHistoryAsync(instance.Version, write.History, cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc/>
	public async Task UpdateAsync(SagaWrite write, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(write);
		SagaInstance instance = write.Instance;
		DataSagaInstance row = ToRow(instance);
		Guid id = instance.Id;
		long expected = write.ExpectedVersion;

		int updated = await _instances
			.UpdateAsync(
				DataQuery.For<DataSagaInstance>().Where(stored => stored.KeyId == id && stored.Version == expected).Build(),
				DataUpdater.For<DataSagaInstance>()
					.SetProperty(stored => stored.Status, row.Status)
					.SetProperty(stored => stored.CurrentState, row.CurrentState)
					.SetProperty(stored => stored.ActiveSteps, row.ActiveSteps)
					.SetProperty(stored => stored.CompletedSteps, row.CompletedSteps)
					.SetProperty(stored => stored.PastPivot, row.PastPivot)
					.SetProperty(stored => stored.Data, row.Data)
					.SetProperty(stored => stored.Metadata, row.Metadata)
					.SetProperty(stored => stored.Version, row.Version)
					.SetProperty(stored => stored.UpdatedOn, row.UpdatedOn)
					.SetProperty(stored => stored.CompletedOn, row.CompletedOn)
					.SetProperty(stored => stored.DeadlineOn, row.DeadlineOn)
					.SetProperty(stored => stored.EndReason, row.EndReason)
					.SetProperty(stored => stored.EndDetail, row.EndDetail),
				cancellationToken)
			.ConfigureAwait(false);
		if (updated == 0)
		{
			throw new SagaConcurrencyException($"The saga instance '{id}' is no longer at version {expected}: another message changed it.")
			{
				SagaId = id,
				ExpectedVersion = expected,
			};
		}

		await InsertKeysAsync(instance, write.NewKeys, cancellationToken).ConfigureAwait(false);
		await AppendHistoryAsync(instance.Version, write.History, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>Appends history records without changing the instance (a message ignored).</summary>
	/// <param name="version">The instance's current version.</param>
	/// <param name="records">The records.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>A task.</returns>
	public async Task AppendHistoryAsync(long version, IReadOnlyList<SagaHistoryRecord> records, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(records);
		if (records.Count == 0)
		{
			return;
		}

		var rows = new List<DataSagaHistory>(records.Count);
		for (int position = 0; position < records.Count; position++)
		{
			SagaHistoryRecord record = records[position];
			rows.Add(new DataSagaHistory
			{
				KeyId = Guid.CreateVersion7(),
				SagaId = record.SagaId,
				SagaName = record.SagaName,
				Version = version,
				Position = position,
				Kind = record.Kind.ToString(),
				FromState = record.FromState,
				ToState = record.ToState,
				Step = record.Step,
				EventId = record.EventId,
				EventName = Truncate(record.EventName, 200),
				CorrelationId = Truncate(record.CorrelationId, 100),
				Detail = Truncate(record.Detail, 4000),
				CreatedOn = record.OccurredOn.UtcDateTime,
			});
		}

		_ = await _history.InsertAsync(rows, cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc/>
	public IAsyncPagedEnumerable<SagaInstance> QueryAsync(SagaQuery query, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(query);
		ArgumentOutOfRangeException.ThrowIfNegative(query.Skip);
		ArgumentOutOfRangeException.ThrowIfLessThan(query.Take, 1);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(query.Take, 1000);

		DataQueryBuilder<DataSagaInstance> builder = DataQuery.For<DataSagaInstance>();
		if (query.Name is { } name)
		{
			builder = builder.Where(row => row.Name == name);
		}

		if (query.Status is { } status)
		{
			string statusName = status.ToString();
			builder = builder.Where(row => row.Status == statusName);
		}

		if (query.DeadlineBefore is { } deadline)
		{
			DateTime before = deadline.UtcDateTime;
			builder = builder.Where(row => row.DeadlineOn != null && row.DeadlineOn < before);
		}

		// Instances created at the same instant need a unique key last, or pages overlap and miss rows. The id is unique;
		// as a version 7 GUID it also follows the creation order where the database sorts GUIDs by their bytes
		// (PostgreSQL, SQLite), not on SQL Server, whose uniqueidentifier order differs: the pages stay exact there too.
		return _instances
			.QueryPagedAsync(
				builder
					.OrderByDescending(row => row.CreatedOn)
					.ThenByDescending(row => row.KeyId)
					.Skip(query.Skip)
					.Take(query.Take)
					.Build(),
				cancellationToken)
			.Select(ToInstance);
	}

	/// <inheritdoc/>
	public async Task<IReadOnlyList<SagaHistoryRecord>> ReadHistoryAsync(Guid sagaId, CancellationToken cancellationToken = default)
	{
		var records = new List<SagaHistoryRecord>();
		await foreach (DataSagaHistory row in _history
			.QueryAsync(
				DataQuery.For<DataSagaHistory>()
					.Where(row => row.SagaId == sagaId)
					.OrderBy(row => row.CreatedOn)
					.ThenBy(row => row.Version)
					.ThenBy(row => row.Position)
					.Build(),
				cancellationToken)
			.ConfigureAwait(false))
		{
			records.Add(new SagaHistoryRecord
			{
				SagaId = row.SagaId,
				SagaName = row.SagaName,
				Kind = Enum.Parse<SagaHistoryKind>(row.Kind),
				FromState = row.FromState,
				ToState = row.ToState,
				Step = row.Step,
				EventId = row.EventId,
				EventName = row.EventName,
				CorrelationId = row.CorrelationId,
				Detail = row.Detail,
				OccurredOn = Utc(row.CreatedOn),
			});
		}

		return records;
	}

	/// <inheritdoc/>
	public async Task<IReadOnlyDictionary<SagaStatus, long>> CountByStatusAsync(string? sagaName, CancellationToken cancellationToken = default)
	{
		var counts = new Dictionary<SagaStatus, long>();
		foreach (SagaStatus status in Enum.GetValues<SagaStatus>())
		{
			string statusName = status.ToString();
			DataQueryBuilder<DataSagaInstance> builder = DataQuery.For<DataSagaInstance>().Where(row => row.Status == statusName);
			if (sagaName is not null)
			{
				builder = builder.Where(row => row.Name == sagaName);
			}

			long count = await _instances.CountAsync(builder.Build(), cancellationToken).ConfigureAwait(false);
			if (count > 0)
			{
				counts[status] = count;
			}
		}

		return counts;
	}

	/// <inheritdoc/>
	public Task<long> CountOverdueAsync(DateTimeOffset before, CancellationToken cancellationToken = default)
	{
		DateTime bound = before.UtcDateTime;
		const string running = nameof(SagaStatus.Running);
		const string compensating = nameof(SagaStatus.Compensating);
		return _instances.CountAsync(
			DataQuery.For<DataSagaInstance>()
				.Where(row => (row.Status == running || row.Status == compensating) && row.DeadlineOn != null && row.DeadlineOn < bound)
				.Build(),
			cancellationToken);
	}

	/// <inheritdoc/>
	public async Task<IReadOnlyList<SagaVersionCount>> CountActiveByVersionAsync(CancellationToken cancellationToken = default)
	{
		string[] statuses = ActiveStatuses;
		var counts = new List<SagaVersionCount>();
		await foreach (VersionRow row in _instances
			.QueryAsync(
				DataQuery.For<DataSagaInstance>()
					.Where(row => statuses.Contains(row.Status))
					.GroupBy(row => row.Name)
					.GroupBy(row => row.DefinitionVersion)
					.Select(row => new VersionRow(row.Name, row.DefinitionVersion, SqlFunctions.Count())),
				cancellationToken)
			.ConfigureAwait(false))
		{
			counts.Add(new SagaVersionCount(row.Name, row.DefinitionVersion, row.Count));
		}

		return counts;
	}

	/// <inheritdoc/>
	public async Task<int> PurgeAsync(DateTimeOffset before, int batchSize, CancellationToken cancellationToken = default)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
		DateTime bound = before.UtcDateTime;
		const string completed = nameof(SagaStatus.Completed);
		const string compensated = nameof(SagaStatus.Compensated);

		var ids = new List<Guid>();
		await foreach (Guid id in _instances
			.QueryAsync(
				DataQuery.For<DataSagaInstance>()
					.Where(row => (row.Status == completed || row.Status == compensated) && row.CompletedOn != null && row.CompletedOn < bound)
					.OrderBy(row => row.CompletedOn)
					.Take(batchSize)
					.Select(row => row.KeyId),
				cancellationToken)
			.ConfigureAwait(false))
		{
			ids.Add(id);
		}

		if (ids.Count == 0)
		{
			return 0;
		}

		_ = await _history.DeleteAsync(DataQuery.For<DataSagaHistory>().Where(row => ids.Contains(row.SagaId)).Build(), cancellationToken)
			.ConfigureAwait(false);
		_ = await _correlations.DeleteAsync(DataQuery.For<DataSagaCorrelation>().Where(row => ids.Contains(row.SagaId)).Build(), cancellationToken)
			.ConfigureAwait(false);
		return await _instances.DeleteAsync(DataQuery.For<DataSagaInstance>().Where(row => ids.Contains(row.KeyId)).Build(), cancellationToken)
			.ConfigureAwait(false);
	}

	/// <inheritdoc/>
	public async Task<int> PruneHistoryAsync(DateTimeOffset before, int batchSize, CancellationToken cancellationToken = default)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
		DateTime bound = before.UtcDateTime;
		const string created = nameof(SagaHistoryKind.Created);

		var ids = new List<Guid>();
		await foreach (Guid id in _history
			.QueryAsync(
				DataQuery.For<DataSagaHistory>()
					.Where(row => row.CreatedOn < bound && row.Kind != created)
					.OrderBy(row => row.CreatedOn)
					.Take(batchSize)
					.Select(row => row.KeyId),
				cancellationToken)
			.ConfigureAwait(false))
		{
			ids.Add(id);
		}

		return ids.Count == 0
			? 0
			: await _history.DeleteAsync(DataQuery.For<DataSagaHistory>().Where(row => ids.Contains(row.KeyId)).Build(), cancellationToken)
				.ConfigureAwait(false);
	}

	private async Task InsertKeysAsync(SagaInstance instance, IReadOnlyList<SagaCorrelationKey> keys, CancellationToken cancellationToken)
	{
		if (keys.Count == 0)
		{
			return;
		}

		DateTime now = instance.ModifiedOn.UtcDateTime;
		List<DataSagaCorrelation> rows = [.. keys.Select(key => new DataSagaCorrelation
		{
			SagaName = instance.Name,
			CorrelationKey = key.Key,
			SagaId = instance.Id,
			Step = key.Step,
			CreatedOn = now,
		})];

		try
		{
			_ = await _correlations.InsertAsync(rows, cancellationToken).ConfigureAwait(false);
		}
		catch (DbException exception) when (IsDuplicateKey(exception))
		{
			throw new SagaConcurrencyException(
				$"A correlation key of the saga '{instance.Name}' belongs to another instance (a concurrent start).", exception)
			{
				SagaId = instance.Id,
			};
		}
	}

	// The unique-violation codes, read through System.Data's dialect definitions: PostgreSQL 23505, SQL Server 2627
	// (primary key) or 2601 (unique index), SQLite SQLITE_CONSTRAINT (19) with its unique-violation message.
	private static bool IsDuplicateKey(DbException failure) =>
		SqlDialectDefinition.PostgreSql.GetErrorCode(failure) == "23505"
		|| SqlDialectDefinition.SqlServer.GetErrorCode(failure) is "2627" or "2601"
		|| (SqlDialectDefinition.Sqlite.GetErrorCode(failure) == "19"
			&& failure.Message.Contains("UNIQUE constraint failed", StringComparison.Ordinal));

	private static DataSagaInstance ToRow(SagaInstance instance) => new()
	{
		KeyId = instance.Id,
		Name = instance.Name,
		DefinitionVersion = instance.DefinitionVersion,
		CorrelationId = Truncate(instance.CorrelationId, 100)!,
		Status = instance.Status.ToString(),
		CurrentState = instance.CurrentState,
		ActiveSteps = JsonSerializer.Serialize([.. instance.ActiveSteps], SagaStateJsonContext.Default.ListSagaActiveStep),
		CompletedSteps = JsonSerializer.Serialize([.. instance.CompletedSteps], SagaStateJsonContext.Default.ListString),
		PastPivot = instance.PastPivot,
		Data = instance.Data,
		Metadata = JsonSerializer.Serialize(new Dictionary<string, string?>(instance.Metadata), SagaStateJsonContext.Default.DictionaryStringString),
		Version = instance.Version,
		CreatedOn = instance.CreatedOn.UtcDateTime,
		UpdatedOn = instance.ModifiedOn.UtcDateTime,
		CompletedOn = instance.CompletedOn?.UtcDateTime,
		DeadlineOn = instance.DeadlineOn?.UtcDateTime,
		EndReason = instance.End?.Reason.ToString(),
		EndDetail = Truncate(instance.End?.Detail, 4000),
	};

	private static SagaInstance ToInstance(DataSagaInstance row) => new()
	{
		Id = row.KeyId,
		Name = row.Name,
		DefinitionVersion = row.DefinitionVersion,
		CorrelationId = row.CorrelationId,
		Status = Enum.Parse<SagaStatus>(row.Status),
		CurrentState = row.CurrentState,
		ActiveSteps = JsonSerializer.Deserialize(row.ActiveSteps, SagaStateJsonContext.Default.ListSagaActiveStep) ?? [],
		CompletedSteps = JsonSerializer.Deserialize(row.CompletedSteps, SagaStateJsonContext.Default.ListString) ?? [],
		PastPivot = row.PastPivot,
		Data = row.Data,
		Metadata = JsonSerializer.Deserialize(row.Metadata, SagaStateJsonContext.Default.DictionaryStringString) ?? [],
		Version = row.Version,
		CreatedOn = Utc(row.CreatedOn),
		ModifiedOn = Utc(row.UpdatedOn),
		CompletedOn = row.CompletedOn is { } completedOn ? Utc(completedOn) : null,
		DeadlineOn = row.DeadlineOn is { } deadlineOn ? Utc(deadlineOn) : null,
		End = row.EndReason is { } reason ? new SagaEnd(Enum.Parse<SagaEndReason>(reason), row.EndDetail) : null,
	};

	private static DateTimeOffset Utc(DateTime value) =>
		new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

	private static string? Truncate(string? value, int length) =>
		value is null || value.Length <= length ? value : value[..length];

	private sealed record VersionRow(string Name, int DefinitionVersion, int Count);
}
