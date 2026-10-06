using System.Events;
using System.Events.DomainEvents;

namespace Social.Api.Domain;

[EventName("Social.AccountRegistered.v1")]
public sealed record AccountRegistered : DomainEvent
{
	public required string Name { get; init; }
	public required string Email { get; init; }
	public required DateOnly BirthDate { get; init; }
	public required string PasswordHash { get; init; }
}

[EventName("Social.AccountDeleted.v1")]
public sealed record AccountDeleted : DomainEvent;
