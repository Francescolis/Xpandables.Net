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
using System.Events.DomainEvents;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Data;

/// <summary>The <see cref="IEventSubscriptionStore"/> over the <c>EventSubscriptions</c> table.</summary>
/// <param name="unitOfWork">The events unit of work.</param>
internal sealed class EventSubscriptionStore([FromKeyedServices(EventStoreServiceKeys.UnitOfWork)] IDataUnitOfWork unitOfWork)
	: IEventSubscriptionStore
{
	internal const string Active = "ACTIVE";
	internal const string Faulted = "FAULTED";

	private readonly IDataRepository<DataEventSubscription> _subscriptions = unitOfWork.GetRepository<DataEventSubscription>();

	/// <inheritdoc/>
	public async Task<IReadOnlyList<EventSubscriptionInfo>> ListAsync(CancellationToken cancellationToken = default)
	{
		var list = new List<EventSubscriptionInfo>();
		await foreach (DataEventSubscription row in _subscriptions
			.QueryAsync(DataQuery.For<DataEventSubscription>().OrderBy(s => s.Name).Build(), cancellationToken)
			.ConfigureAwait(false))
		{
			// '$' names are the library's own leases.
			if (!row.Name.StartsWith('$', StringComparison.Ordinal))
			{
				list.Add(new EventSubscriptionInfo(
					row.Name,
					EventPosition.TryParse(row.Position, out EventPosition position) ? position : throw Malformed(row.Name, "position", row.Position),
					row.Status switch
					{
						Active => EventSubscriptionStatus.Active,
						Faulted => EventSubscriptionStatus.Faulted,
						_ => throw Malformed(row.Name, "status", row.Status),
					},
					row.Owner,
					StoredTime.AsUtc(row.LeaseUntil),
					row.Failures,
					row.LastError,
					StoredTime.AsUtc(row.UpdatedOn)));
			}
		}

		return list;
	}

	/// <inheritdoc/>
	public async Task<bool> ResetPositionAsync(string name, EventPosition position, CancellationToken cancellationToken = default)
	{
		ThrowIfReserved(name);
		string checkpoint = position.ToString();

		// The lease goes too: a batch in flight saves only while its instance owns the row, so it stops instead of saving
		// over the reset, even when it started from the very position of the reset.
		return await _subscriptions.UpdateAsync(
				ByName(name),
				FailuresCleared()
					.SetProperty(s => s.Position, checkpoint)
					.SetProperty(s => s.Owner, (string?)null)
					.SetProperty(s => s.LeaseUntil, (DateTime?)null),
				cancellationToken)
			.ConfigureAwait(false) == 1;
	}

	/// <inheritdoc/>
	public async Task<bool> ResumeAsync(string name, CancellationToken cancellationToken = default)
	{
		ThrowIfReserved(name);
		return await _subscriptions.UpdateAsync(ByName(name), FailuresCleared().SetProperty(s => s.Status, Active), cancellationToken)
			.ConfigureAwait(false) == 1;
	}

	// '$' names are the library's own leases: no one lists or changes them through this store.
	private static void ThrowIfReserved(string name)
	{
		ArgumentNullException.ThrowIfNull(name);
		if (name.StartsWith('$', StringComparison.Ordinal))
		{
			throw new ArgumentException("Subscription names starting with '$' are reserved for the library's own leases.", nameof(name));
		}
	}

	private static InvalidOperationException Malformed(string name, string column, string value) =>
		new($"Subscription '{name}' has an unknown {column} '{value}': its row was not written by the library.");

	private static DataQuery<DataEventSubscription, DataEventSubscription> ByName(string name) =>
		DataQuery.For<DataEventSubscription>().Where(s => s.Name == name).Build();

	// The failures cleared, on database time; each operation adds what it changes.
	private static DataUpdater<DataEventSubscription> FailuresCleared() =>
		DataUpdater.For<DataEventSubscription>()
			.SetProperty(s => s.Failures, 0)
			.SetProperty(s => s.LastError, (string?)null)
			.SetProperty(s => s.UpdatedOn, s => DataFunctions.UtcNow());
}
