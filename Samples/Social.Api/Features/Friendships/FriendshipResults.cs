using System.Net;
using System.Results;

using Social.Api.Domain;

namespace Social.Api.Features.Friendships;

internal static class FriendshipResults
{
	public static Result From(FriendshipError error) => error switch
	{
		FriendshipError.None => Result.NoContent(),
		FriendshipError.Self => Result.Failure(HttpStatusCode.BadRequest).WithError("id", "You cannot do this with yourself."),
		FriendshipError.BlockedByOther => UnknownUser(),
		FriendshipError.AlreadyRequested => Conflict("A request to this user is already pending."),
		FriendshipError.ReversePending => Conflict("This user already asked you: accept the request instead."),
		FriendshipError.AlreadyFriends => Conflict("You are already friends."),
		FriendshipError.YouBlocked => Conflict("You blocked this user: unblock first."),
		FriendshipError.NoPendingRequest => Conflict("There is no pending request."),
		FriendshipError.NotRecipient => Conflict("Only the recipient answers a request."),
		FriendshipError.NotSender => Conflict("Only the sender cancels a request."),
		FriendshipError.NotFriends => Conflict("You are not friends."),
		FriendshipError.AlreadyBlocked => Conflict("This user is already blocked."),
		FriendshipError.NotBlocked => Conflict("This user is not blocked."),
		_ => throw new ArgumentOutOfRangeException(nameof(error), error, null),
	};

	public static Result UnknownUser() => Result.NotFound("id", "No such user.");

	/// <summary>Another request changed the pair first: the client sends the same request again.</summary>
	public static Result Concurrency()
	{
		Result conflict = Result.Conflict("friendship", "The friendship changed at the same time; try again.");
		_ = conflict.WithHeader("Retry-After", "0").WithExtension("retryable", "true");
		return conflict;
	}

	private static Result Conflict(string message) => Result.Conflict("friendship", message);
}
