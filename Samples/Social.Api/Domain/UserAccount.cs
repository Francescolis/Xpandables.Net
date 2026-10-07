using System.Events.Domain;

namespace Social.Api.Domain;

/// <summary>A user account, one stream per account.</summary>
public sealed class UserAccount : Aggregate, IAggregateFactory<UserAccount>
{
	public UserAccount()
	{
		On<AccountRegistered>(@event =>
		{
			Name = @event.Name;
			Email = @event.Email;
			BirthDate = @event.BirthDate;
			PasswordHash = @event.PasswordHash;
		});
		On<AccountDeleted>(_ => IsDeleted = true);
	}

	public string Name { get; private set; } = string.Empty;
	public string Email { get; private set; } = string.Empty;
	public DateOnly BirthDate { get; private set; }
	public string PasswordHash { get; private set; } = string.Empty;
	public bool IsDeleted { get; private set; }

	public static UserAccount Create(CreateArgs args) => new();

	public static UserAccount Register(Guid id, string name, string email, DateOnly birthDate, string passwordHash)
	{
		var account = new UserAccount();
		account.AppendEvent(new AccountRegistered
		{
			StreamId = id,
			Name = name,
			Email = email,
			BirthDate = birthDate,
			PasswordHash = passwordHash,
		});
		return account;
	}

	/// <summary>Deletes the account; <see langword="false"/> when it already is.</summary>
	public bool Delete()
	{
		if (IsDeleted)
		{
			return false;
		}

		AppendEvent(new AccountDeleted { StreamId = StreamId });
		return true;
	}
}
