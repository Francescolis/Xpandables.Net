using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data;

namespace Social.Api.Persistence;

[DataRecord]
[Table("Users", Schema = "Social")]
public sealed class UserRow
{
	[Key] public Guid Id { get; set; }
	public string Name { get; set; } = string.Empty;
	public string Email { get; set; } = string.Empty;
	public DateOnly BirthDate { get; set; }
	public string PasswordHash { get; set; } = string.Empty;
	public DateTimeOffset RegisteredOn { get; set; }
}

[DataRecord]
[Table("Friendships", Schema = "Social")]
public sealed class FriendshipRow
{
	[Key] public Guid UserLow { get; set; }
	[Key] public Guid UserHigh { get; set; }
	public string Status { get; set; } = FriendshipRowStatus.Requested;
	public Guid? RequestedBy { get; set; }
	public DateTimeOffset UpdatedOn { get; set; }
}

public static class FriendshipRowStatus
{
	public const string Requested = "requested";
	public const string Friends = "friends";
}

[DataRecord]
[Table("Blocks", Schema = "Social")]
public sealed class BlockRow
{
	[Key] public Guid BlockerId { get; set; }
	[Key] public Guid BlockedId { get; set; }
}

[DataRecord]
[Table("Notifications", Schema = "Social")]
public sealed class NotificationRow
{
	[Key] public Guid Id { get; set; }
	public Guid UserId { get; set; }
	public string Kind { get; set; } = string.Empty;
	public Guid OtherUserId { get; set; }
	public string OtherUserName { get; set; } = string.Empty;
	public DateTimeOffset OccurredOn { get; set; }
	public DateTimeOffset? ReadOn { get; set; }
	public DateTimeOffset? DeliveredOn { get; set; }
}
