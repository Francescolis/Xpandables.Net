using System.Data;
using System.Events;

using Social.Api.Domain;
using Social.Api.Persistence;
using Social.Api.Security;

namespace Social.Api.Projections;

/// <summary>Keeps <c>Users</c> in the append's transaction (the unique e-mail index refuses a second account), and
/// removes everything a deleted account leaves in the read tables.</summary>
public sealed class AccountProjection(
	IDataRepository<UserRow> users,
	IDataRepository<BlockRow> blocks,
	IDataRepository<NotificationRow> notifications,
	IDataUnitOfWork unitOfWork,
	DeletedAccounts deleted,
	TimeProvider clock) : IEventConsumer<AccountRegistered>, IEventConsumer<AccountDeleted>
{
	public async Task ConsumeAsync(AccountRegistered @event, CancellationToken cancellationToken = default) =>
		_ = await users.InsertAsync(new UserRow
		{
			Id = @event.StreamId,
			Name = @event.Name,
			Email = @event.Email,
			BirthDate = @event.BirthDate,
			PasswordHash = @event.PasswordHash,
			RegisteredOn = clock.GetUtcNow(),
		}, cancellationToken).ConfigureAwait(false);

	public async Task ConsumeAsync(AccountDeleted @event, CancellationToken cancellationToken = default)
	{
		Guid id = @event.StreamId;
		_ = await blocks.DeleteAsync(DataQuery.For<BlockRow>().Where(row => row.BlockerId == id || row.BlockedId == id).Build(), cancellationToken).ConfigureAwait(false);
		_ = await notifications.DeleteAsync(DataQuery.For<NotificationRow>().Where(row => row.UserId == id).Build(), cancellationToken).ConfigureAwait(false);
		_ = await users.DeleteAsync(DataQuery.For<UserRow>().Where(row => row.Id == id).Build(), cancellationToken).ConfigureAwait(false);

		// The tokens are refused once the deletion is committed, never before (a rollback keeps the account).
		IDataTransaction transaction = unitOfWork.CurrentTransaction
			?? throw new InvalidOperationException("An account is deleted inside the append's transaction.");
		DateTimeOffset deletedOn = clock.GetUtcNow();
		transaction.OnCommitted(() => deleted.Add(id, deletedOn));
	}
}
