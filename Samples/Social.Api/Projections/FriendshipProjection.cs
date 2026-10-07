using System.Data;
using System.Events;

using Social.Api.Domain;
using Social.Api.Persistence;
using Social.Contracts;

namespace Social.Api.Projections;

/// <summary>Keeps <c>Friendships</c>, <c>Blocks</c> and <c>Notifications</c> in the append's transaction: a notification
/// is there as soon as the action that raised it returns.</summary>
public sealed class FriendshipProjection(
	IDataRepository<FriendshipRow> friendships,
	IDataRepository<BlockRow> blocks,
	IDataRepository<UserRow> users,
	IDataRepository<NotificationRow> notifications,
	TimeProvider clock) :
	IEventConsumer<FriendRequested>,
	IEventConsumer<FriendRequestAccepted>,
	IEventConsumer<FriendRequestDeclined>,
	IEventConsumer<FriendRequestCancelled>,
	IEventConsumer<FriendshipEnded>,
	IEventConsumer<UserBlocked>,
	IEventConsumer<UserUnblocked>,
	IEventConsumer<PairDissolved>
{
	public async Task ConsumeAsync(FriendRequested @event, CancellationToken cancellationToken = default)
	{
		_ = await friendships.InsertAsync(new FriendshipRow
		{
			UserLow = @event.UserLow,
			UserHigh = @event.UserHigh,
			Status = FriendshipRowStatus.Requested,
			RequestedBy = @event.From,
			UpdatedOn = clock.GetUtcNow(),
		}, cancellationToken).ConfigureAwait(false);
		await NotifyAsync(@event.To, NotificationKinds.FriendRequestReceived, @event.From, cancellationToken).ConfigureAwait(false);
	}

	public async Task ConsumeAsync(FriendRequestAccepted @event, CancellationToken cancellationToken = default)
	{
		(Guid low, Guid high) = (@event.UserLow, @event.UserHigh);
		_ = await friendships.UpdateAsync(
			DataQuery.For<FriendshipRow>().Where(row => row.UserLow == low && row.UserHigh == high).Build(),
			DataUpdater.For<FriendshipRow>()
				.SetProperty(row => row.Status, FriendshipRowStatus.Friends)
				.SetProperty(row => row.RequestedBy, (Guid?)null)
				.SetProperty(row => row.UpdatedOn, clock.GetUtcNow()),
			cancellationToken).ConfigureAwait(false);
		await NotifyAsync(Other(@event, @event.By), NotificationKinds.FriendRequestAccepted, @event.By, cancellationToken).ConfigureAwait(false);
	}

	public Task ConsumeAsync(FriendRequestDeclined @event, CancellationToken cancellationToken = default) =>
		RemovePairAsync(@event, cancellationToken);

	public Task ConsumeAsync(FriendRequestCancelled @event, CancellationToken cancellationToken = default) =>
		RemovePairAsync(@event, cancellationToken);

	public async Task ConsumeAsync(FriendshipEnded @event, CancellationToken cancellationToken = default)
	{
		await RemovePairAsync(@event, cancellationToken).ConfigureAwait(false);
		await NotifyEndedAsync(@event, cancellationToken).ConfigureAwait(false);
	}

	public async Task ConsumeAsync(UserBlocked @event, CancellationToken cancellationToken = default)
	{
		await RemovePairAsync(@event, cancellationToken).ConfigureAwait(false);
		_ = await blocks.InsertAsync(new BlockRow { BlockerId = @event.Blocker, BlockedId = @event.Blocked }, cancellationToken).ConfigureAwait(false);
		if (@event.EndedFriendship)
		{
			await NotifyEndedAsync(@event, cancellationToken).ConfigureAwait(false);
		}
	}

	public async Task ConsumeAsync(UserUnblocked @event, CancellationToken cancellationToken = default)
	{
		(Guid blocker, Guid blocked) = (@event.Blocker, @event.Blocked);
		_ = await blocks.DeleteAsync(
			DataQuery.For<BlockRow>().Where(row => row.BlockerId == blocker && row.BlockedId == blocked).Build(),
			cancellationToken).ConfigureAwait(false);
	}

	public async Task ConsumeAsync(PairDissolved @event, CancellationToken cancellationToken = default)
	{
		await RemovePairAsync(@event, cancellationToken).ConfigureAwait(false);
		(Guid low, Guid high) = (@event.UserLow, @event.UserHigh);
		_ = await blocks.DeleteAsync(
			DataQuery.For<BlockRow>().Where(row =>
				(row.BlockerId == low && row.BlockedId == high) || (row.BlockerId == high && row.BlockedId == low)).Build(),
			cancellationToken).ConfigureAwait(false);
		if (@event.WereFriends)
		{
			await NotifyAsync(Other(@event, @event.DeletedUser), NotificationKinds.FriendAccountDeleted, @event.DeletedUser, cancellationToken).ConfigureAwait(false);
		}
	}

	private static Guid Other(FriendshipEvent @event, Guid one) => one == @event.UserLow ? @event.UserHigh : @event.UserLow;

	private async Task RemovePairAsync(FriendshipEvent @event, CancellationToken cancellationToken)
	{
		(Guid low, Guid high) = (@event.UserLow, @event.UserHigh);
		_ = await friendships.DeleteAsync(
			DataQuery.For<FriendshipRow>().Where(row => row.UserLow == low && row.UserHigh == high).Build(),
			cancellationToken).ConfigureAwait(false);
	}

	private async Task NotifyEndedAsync(FriendshipEvent @event, CancellationToken cancellationToken)
	{
		await NotifyAsync(@event.UserLow, NotificationKinds.FriendshipEnded, @event.UserHigh, cancellationToken).ConfigureAwait(false);
		await NotifyAsync(@event.UserHigh, NotificationKinds.FriendshipEnded, @event.UserLow, cancellationToken).ConfigureAwait(false);
	}

	private async Task NotifyAsync(Guid recipient, string kind, Guid other, CancellationToken cancellationToken)
	{
		DateTimeOffset now = clock.GetUtcNow();
		_ = await notifications.InsertAsync(new NotificationRow
		{
			Id = Guid.CreateVersion7(),
			UserId = recipient,
			Kind = kind,
			OtherUserId = other,
			OtherUserName = await users.OfAsync(other, cancellationToken).ConfigureAwait(false),
			OccurredOn = now,
			DeliveredOn = now,
		}, cancellationToken).ConfigureAwait(false);
	}
}
