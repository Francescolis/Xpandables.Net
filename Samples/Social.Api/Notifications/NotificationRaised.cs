using System.Events;
using System.Events.IntegrationEvents;

namespace Social.Api.Notifications;

/// <summary>A notification for <see cref="RecipientId"/>, queued in the outbox of the transaction that caused it.</summary>
[EventName("Social.NotificationRaised.v1")]
public sealed record NotificationRaised : IntegrationEvent
{
	public required Guid RecipientId { get; init; }
	public required string Kind { get; init; }
	public required Guid OtherUserId { get; init; }
	public required string OtherUserName { get; init; }
}
