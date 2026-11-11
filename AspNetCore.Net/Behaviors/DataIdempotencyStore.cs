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
#pragma warning disable IDE0130 // Namespace does not match folder structure
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data;

namespace System.Handlers;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// An <see cref="IIdempotencyStore"/> over Xpandables.Data: entries live in the table <c>IdempotencyEntries</c>
/// (<see cref="IdempotencyTableScripts"/>) and are written through the request's <see cref="IDataUnitOfWork"/>, so an
/// entry commits or rolls back with the handler's writes.
/// </summary>
/// <remarks>
/// <para>An entry found expired is deleted at once, in the caller's transaction, so that its key can be saved again;
/// <see cref="PurgeExpiredAsync"/> removes the others: call it periodically, from a scheduled job or a hosted
/// service.</para>
/// <para>An unscoped key (<see cref="IdempotencyEntry.Scope"/> <see langword="null"/>) is stored with a single space in
/// the <c>Scope</c> column, which is part of the primary key: Oracle stores an empty string as <c>NULL</c>, and a
/// valid scope never contains a space.</para>
/// </remarks>
public sealed class DataIdempotencyStore : IIdempotencyStore
{
	/// <summary>The <c>Scope</c> of an unscoped key.</summary>
	private const string Unscoped = " ";

	private readonly IDataRepository<IdempotencyRecord> _entries;
	private readonly TimeProvider _clock;

	/// <summary>Creates the store.</summary>
	/// <param name="unitOfWork">The request's unit of work: the store's commands join its transaction.</param>
	/// <param name="timeProvider">The clock expiry is read with; <see cref="TimeProvider.System"/> when
	/// <see langword="null"/>.</param>
	/// <exception cref="ArgumentNullException"><paramref name="unitOfWork"/> is <see langword="null"/>.</exception>
	public DataIdempotencyStore(IDataUnitOfWork unitOfWork, TimeProvider? timeProvider = null)
	{
		ArgumentNullException.ThrowIfNull(unitOfWork);

		_entries = unitOfWork.GetRepository<IdempotencyRecord>();
		_clock = timeProvider ?? TimeProvider.System;
	}

	/// <inheritdoc/>
	/// <exception cref="ArgumentException"><paramref name="key"/>, or <paramref name="scope"/> when it is not
	/// <see langword="null"/>, is not 1 to 200 visible ASCII characters.</exception>
	public async ValueTask<IdempotencyEntry?> FindAsync(
		string key,
		string requestName,
		string? scope,
		CancellationToken cancellationToken)
	{
		RequireKey(key);
		ArgumentException.ThrowIfNullOrEmpty(requestName);
		string column = ScopeColumn(scope);

		IdempotencyRecord? record = await _entries
			.QueryFirstOrDefaultAsync(ByKey(key, requestName, column), cancellationToken)
			.ConfigureAwait(false);

		if (record is null)
		{
			return null;
		}

		DateTime now = _clock.GetUtcNow().UtcDateTime;
		if (record.ExpiresOn <= now)
		{
			// Only while still expired: an entry another request saved for the key since this read stays.
			DataQuery<IdempotencyRecord, IdempotencyRecord> expired = DataQuery
				.For<IdempotencyRecord>()
				.Where(e => e.IdempotencyKey == key
					&& e.RequestName == requestName
					&& e.Scope == column
					&& e.ExpiresOn <= now)
				.Build();

			_ = await _entries.DeleteAsync(expired, cancellationToken).ConfigureAwait(false);
			return null;
		}

		return new IdempotencyEntry
		{
			Key = record.IdempotencyKey,
			RequestName = record.RequestName,
			Scope = scope,
			StatusCode = record.StatusCode,
			ResponseJson = record.ResponseJson,
			CreatedOn = DateTime.SpecifyKind(record.CreatedOn, DateTimeKind.Utc),
			ExpiresOn = DateTime.SpecifyKind(record.ExpiresOn, DateTimeKind.Utc),
		};
	}

	/// <inheritdoc/>
	/// <remarks>A key already saved for the request and scope fails with the provider's unique-key violation, an
	/// expired entry included: <see cref="FindAsync"/>, which the idempotency behavior calls first, deletes
	/// it.</remarks>
	/// <exception cref="ArgumentException"><see cref="IdempotencyEntry.CreatedOn"/> or
	/// <see cref="IdempotencyEntry.ExpiresOn"/> is not a UTC time, or <see cref="IdempotencyEntry.Key"/>, or
	/// <see cref="IdempotencyEntry.Scope"/> when it is not <see langword="null"/>, is not 1 to 200 visible ASCII
	/// characters.</exception>
	public async ValueTask SaveAsync(IdempotencyEntry entry, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(entry);
		RequireKey(entry.Key);
		if (entry.CreatedOn.Kind != DateTimeKind.Utc || entry.ExpiresOn.Kind != DateTimeKind.Utc)
		{
			throw new ArgumentException("The times of an idempotency entry must be UTC.", nameof(entry));
		}

		_ = await _entries.InsertAsync(
			new IdempotencyRecord
			{
				IdempotencyKey = entry.Key,
				RequestName = entry.RequestName,
				Scope = ScopeColumn(entry.Scope),
				StatusCode = entry.StatusCode,
				ResponseJson = entry.ResponseJson,
				CreatedOn = entry.CreatedOn,
				ExpiresOn = entry.ExpiresOn,
			},
			cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc/>
	public async ValueTask<int> PurgeExpiredAsync(int batchSize, CancellationToken cancellationToken)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

		DateTime now = _clock.GetUtcNow().UtcDateTime;

		// The expiry of the batchSize-th oldest expired entry bounds the batch; the entries sharing it go with it.
		DataQuery<IdempotencyRecord, DateTime> oldest = DataQuery
			.For<IdempotencyRecord>()
			.Where(e => e.ExpiresOn <= now)
			.OrderBy(e => e.ExpiresOn)
			.Take(batchSize)
			.Select(e => e.ExpiresOn);

		DateTime? bound = null;
		await foreach (DateTime expiresOn in _entries.QueryAsync(oldest, cancellationToken).ConfigureAwait(false))
		{
			bound = expiresOn;
		}

		if (bound is not { } cutoff)
		{
			return 0;
		}

		DataQuery<IdempotencyRecord, IdempotencyRecord> batch = DataQuery
			.For<IdempotencyRecord>()
			.Where(e => e.ExpiresOn <= cutoff)
			.Build();

		return await _entries.DeleteAsync(batch, cancellationToken).ConfigureAwait(false);
	}

	private static DataQuery<IdempotencyRecord, IdempotencyRecord> ByKey(
		string key,
		string requestName,
		string scope) =>
		DataQuery
			.For<IdempotencyRecord>()
			.Where(e => e.IdempotencyKey == key && e.RequestName == requestName && e.Scope == scope)
			.Build();

	/// <summary>The <c>Scope</c> column of <paramref name="scope"/>: <see cref="Unscoped"/> for
	/// <see langword="null"/>; a scope follows the key's rule, so it never is, nor contains, the space.</summary>
	private static string ScopeColumn(string? scope)
	{
		if (scope is null)
		{
			return Unscoped;
		}

		RequireKey(scope, nameof(scope));
		return scope;
	}

	/// <summary>Refuses what the dialects would compare differently: SQL Server and MySQL ignore trailing spaces,
	/// MySQL's ASCII columns refuse other characters.</summary>
	private static void RequireKey(string? value, string name = "key")
	{
		if (!IdempotencyKeys.IsValid(value))
		{
			throw new ArgumentException(
				$"The idempotency {name} must be 1 to {IdempotencyOptions.MaxKeyLength} visible ASCII characters.",
				name);
		}
	}
}

/// <summary>A row of <c>IdempotencyEntries</c>.</summary>
[DataRecord]
[Table(IdempotencyTableScripts.TableName)]
internal sealed class IdempotencyRecord
{
	[Key]
	[Column("IdempotencyKey", TypeName = "varchar(200)")]
	[StringLength(IdempotencyOptions.MaxKeyLength)]
	public required string IdempotencyKey { get; init; }

	[Key]
	[Column("RequestName", TypeName = "varchar(400)")]
	[StringLength(IdempotencyKeys.MaxRequestNameLength)]
	public required string RequestName { get; init; }

	[Key]
	[Column("Scope", TypeName = "varchar(200)")]
	[StringLength(IdempotencyOptions.MaxKeyLength)]
	public required string Scope { get; init; }

	[Column("StatusCode")]
	public required int StatusCode { get; init; }

	[Column("ResponseJson")]
	public string? ResponseJson { get; init; }

	[Column("CreatedOn")]
	public required DateTime CreatedOn { get; init; }

	[Column("ExpiresOn")]
	public required DateTime ExpiresOn { get; init; }
}
