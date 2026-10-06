using System.Data;
using System.Events;
using System.Events.IntegrationEvents;

using Social.Api.Persistence;

namespace Social.Api.Notifications;

/// <summary>Writes a delivered notification once (the inbox drops a redelivered event), stamped with its delivery
/// time; a recipient deleted since the event was queued gets nothing.</summary>
public sealed class NotificationWriter(
	IDataRepository<NotificationRow> notifications,
	IDataRepository<UserRow> users,
	TimeProvider clock) : IEventConsumer<NotificationRaised>, IInboxConsumer
{
	public string Consumer => "Social.NotificationWriter";

	public async Task ConsumeAsync(NotificationRaised @event, CancellationToken cancellationToken = default)
	{
		Guid recipient = @event.RecipientId;
		if (!await users.ExistsAsync(DataQuery.For<UserRow>().Where(row => row.Id == recipient).Build(), cancellationToken).ConfigureAwait(false))
		{
			return;
		}

		_ = await notifications.InsertAsync(new NotificationRow
		{
			Id = @event.EventId,
			UserId = recipient,
			Kind = @event.Kind,
			OtherUserId = @event.OtherUserId,
			OtherUserName = @event.OtherUserName,
			OccurredOn = new DateTimeOffset(DateTime.SpecifyKind(@event.OccurredOn, DateTimeKind.Utc)),
			DeliveredOn = clock.GetUtcNow(),
		}, cancellationToken).ConfigureAwait(false);
	}
}
