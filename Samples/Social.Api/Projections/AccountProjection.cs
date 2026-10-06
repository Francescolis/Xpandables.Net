using System.Data;
using System.Events;

using Social.Api.Domain;
using Social.Api.Persistence;
using Social.Api.Security;

namespace Social.Api.Projections;

/// <summary>Keeps <c>Users</c> in the append's transaction: the unique e-mail index refuses a second account.</summary>
public sealed class AccountProjection(
	IDataRepository<UserRow> users,
	IDataRepository<BlockRow> blocks,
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
		_ = await users.DeleteAsync(DataQuery.For<UserRow>().Where(row => row.Id == id).Build(), cancellationToken).ConfigureAwait(false);
		unitOfWork.CurrentTransaction?.OnCommitted(() => deleted.Add(id));
	}
}
