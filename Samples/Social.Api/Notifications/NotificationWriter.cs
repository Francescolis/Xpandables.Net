using System.Data;
using System.Events;
using System.Events.IntegrationEvents;

using Social.Api.Persistence;

namespace Social.Api.Notifications;

/// <summary>Writes a delivered notification once (the inbox drops a redelivered event).</summary>
public sealed class NotificationWriter(IDataRepository<NotificationRow> notifications)
	: IEventConsumer<NotificationRaised>, IInboxConsumer
{
	public string Consumer => "Social.NotificationWriter";

	public async Task ConsumeAsync(NotificationRaised @event, CancellationToken cancellationToken = default) =>
		_ = await notifications.InsertAsync(new NotificationRow
		{
			Id = @event.EventId,
			UserId = @event.RecipientId,
			Kind = @event.Kind,
			OtherUserId = @event.OtherUserId,
			OtherUserName = @event.OtherUserName,
			OccurredOn = new DateTimeOffset(DateTime.SpecifyKind(@event.OccurredOn, DateTimeKind.Utc)),
		}, cancellationToken).ConfigureAwait(false);
}
