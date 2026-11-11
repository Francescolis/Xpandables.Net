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
using System.Events.DomainEvents;

namespace System.Events.Data;

/// <summary>
/// The statements of a named subscription's row: lease, checkpoint, fault, dead letters. Lease times are database time
/// (<see cref="DataFunctions.UtcNow"/>): instances never compare their own clocks.
/// </summary>
/// <param name="unitOfWork">The events unit of work; the statements run outside any transaction.</param>
/// <param name="clock">The clock of the creation times (a new row's <c>UpdatedOn</c>, a dead letter's <c>CreatedOn</c>).</param>
internal sealed class EventSubscriptionRows(IDataUnitOfWork unitOfWork, TimeProvider clock)
{
	private readonly IDataRepository<DataEventSubscription> _subscriptions = unitOfWork.GetRepository<DataEventSubscription>();
	private readonly IDataRepository<DataEventSubscriptionDeadLetter> _deadLetters = unitOfWork.GetRepository<DataEventSubscriptionDeadLetter>();

	/// <summary>
	/// Takes or renews the lease of <paramref name="name"/> for <paramref name="owner"/> until database now +
	/// <paramref name="lease"/> (whole seconds, rounded up), when the row is active and unowned, owned by
	/// <paramref name="owner"/>, or its lease expired. A missing row is created at <paramref name="start"/>'s position first.
	/// </summary>
	/// <returns>The row after the update; <see langword="null"/> when another owner holds it or it is faulted.</returns>
	public async Task<DataEventSubscription?> TryAcquireAsync(
		string name,
		string owner,
		TimeSpan lease,
		Func<CancellationToken, Task<EventPosition>> start,
		CancellationToken cancellationToken)
	{
		for (int attempt = 0; ; attempt++)
		{
			int taken = await _subscriptions.UpdateAsync(
				DataQuery.For<DataEventSubscription>()
					.Where(s => s.Name == name && s.Status == EventSubscriptionStore.Active
						&& (s.Owner == owner || s.LeaseUntil == null || s.LeaseUntil < DataFunctions.UtcNow()))
					.Build(),
				Leased(DataUpdater.For<DataEventSubscription>().SetProperty(s => s.Owner, owner), lease)
					.SetProperty(s => s.UpdatedOn, s => DataFunctions.UtcNow()),
				cancellationToken).ConfigureAwait(false);

			if (taken == 1)
			{
				return await _subscriptions.QueryFirstOrDefaultAsync(ByName(name), cancellationToken).ConfigureAwait(false);
			}

			if (attempt > 0 || await _subscriptions.ExistsAsync(ByName(name), cancellationToken).ConfigureAwait(false))
			{
				return null;
			}

			// The first instance ever: the row starts at the start position, unowned, and the next pass takes the lease.
			var row = new DataEventSubscription
			{
				Name = name,
				Position = (await start(cancellationToken).ConfigureAwait(false)).ToString(),
				UpdatedOn = clock.GetUtcNow().UtcDateTime,
			};
			try
			{
				await _subscriptions.InsertAsync(row, cancellationToken).ConfigureAwait(false);
			}
			catch (DbException exception) when (LostRace.IsDuplicateKey(exception, "2627"))
			{
				// Another instance created it first; any other failure fails the poll.
			}
		}
	}

	/// <summary>Saves the checkpoint and renews the lease until database now + <paramref name="lease"/>, when
	/// <paramref name="owner"/> still holds the lease and nobody moved the checkpoint since it was read as
	/// <paramref name="checkpoint"/> (<see cref="IEventSubscriptionStore.ResetPositionAsync"/> also releases the lease, so
	/// a reset to that very checkpoint is not saved over).</summary>
	/// <returns>Whether the row was saved: <see langword="false"/> when the lease is lost or the checkpoint moved.</returns>
	public async Task<bool> SaveAsync(
		string name, string owner, string checkpoint, EventPosition position, int failures, string? lastError, TimeSpan lease,
		CancellationToken cancellationToken) =>
		await _subscriptions.UpdateAsync(
			Held(name, owner, checkpoint),
			Leased(Checkpoint(position, failures, lastError), lease),
			cancellationToken).ConfigureAwait(false) == 1;

	/// <summary>Saves the checkpoint as <see cref="SaveAsync"/> does, marks the subscription faulted and releases the lease.</summary>
	/// <returns>Whether the row was saved.</returns>
	public async Task<bool> FaultAsync(
		string name, string owner, string checkpoint, EventPosition position, int failures, string lastError, CancellationToken cancellationToken) =>
		await _subscriptions.UpdateAsync(
			Held(name, owner, checkpoint),
			Unleased(Checkpoint(position, failures, lastError).SetProperty(s => s.Status, EventSubscriptionStore.Faulted)),
			cancellationToken).ConfigureAwait(false) == 1;

	/// <summary>Releases <paramref name="owner"/>'s lease, so that another instance takes over at once.</summary>
	public Task ReleaseAsync(string name, string owner, CancellationToken cancellationToken) =>
		_subscriptions.UpdateAsync(
			DataQuery.For<DataEventSubscription>().Where(s => s.Name == name && s.Owner == owner).Build(),
			Unleased(DataUpdater.For<DataEventSubscription>().SetProperty(s => s.UpdatedOn, s => DataFunctions.UtcNow())),
			cancellationToken);

	/// <summary>Writes a skipped event to the dead letters; one already there (a duplicate key) is left as it is, and any
	/// other failure is thrown: the subscription does not move past an event whose dead letter was not written.</summary>
	public async Task DeadLetterAsync(string name, Guid eventId, EventPosition position, string error, CancellationToken cancellationToken)
	{
		try
		{
			await _deadLetters.InsertAsync(new DataEventSubscriptionDeadLetter
			{
				SubscriptionName = name,
				EventId = eventId,
				Position = position.ToString(),
				Error = error,
				CreatedOn = clock.GetUtcNow().UtcDateTime,
			}, cancellationToken).ConfigureAwait(false);
		}
		catch (DbException exception) when (LostRace.IsDuplicateKey(exception, "2627"))
		{
			// Dead-lettered before (a reset moved the checkpoint back over it).
		}
	}

	/// <summary>The stored text of a failure: its <see cref="Exception.ToString"/>, at most 4 000 characters.</summary>
	public static string Describe(Exception exception)
	{
		string text = exception.ToString();
		return text.Length <= 4000 ? text : text[..4000];
	}

	private static DataQuery<DataEventSubscription, DataEventSubscription> ByName(string name) =>
		DataQuery.For<DataEventSubscription>().Where(s => s.Name == name).Build();

	private static DataQuery<DataEventSubscription, DataEventSubscription> Held(string name, string owner, string checkpoint) =>
		DataQuery.For<DataEventSubscription>().Where(s => s.Name == name && s.Owner == owner && s.Position == checkpoint).Build();

	// The checkpoint, its failures and the change time (database time).
	private static DataUpdater<DataEventSubscription> Checkpoint(EventPosition position, int failures, string? lastError)
	{
		string saved = position.ToString();
		return DataUpdater.For<DataEventSubscription>()
			.SetProperty(s => s.Position, saved)
			.SetProperty(s => s.Failures, failures)
			.SetProperty(s => s.LastError, lastError)
			.SetProperty(s => s.UpdatedOn, s => DataFunctions.UtcNow());
	}

	// The lease runs until database now + the lease duration, in whole seconds rounded up.
	private static DataUpdater<DataEventSubscription> Leased(DataUpdater<DataEventSubscription> updater, TimeSpan lease)
	{
		double seconds = Math.Ceiling(lease.TotalSeconds);
		return updater.SetProperty(s => s.LeaseUntil, s => (DateTime?)DataFunctions.UtcNow().AddSeconds(seconds));
	}

	// No owner, no lease.
	private static DataUpdater<DataEventSubscription> Unleased(DataUpdater<DataEventSubscription> updater) =>
		updater.SetProperty(s => s.Owner, (string?)null).SetProperty(s => s.LeaseUntil, (DateTime?)null);
}
