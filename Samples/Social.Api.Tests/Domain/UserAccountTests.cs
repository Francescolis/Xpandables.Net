using Social.Api.Domain;

namespace Social.Api.Tests.Domain;

public sealed class UserAccountTests
{
	[Fact]
	public void Register_ThenDelete_Once()
	{
		Guid id = Guid.CreateVersion7();
		UserAccount account = UserAccount.Register(id, "Ada", "ada@x.com", new DateOnly(1990, 1, 1), "hash");

		Assert.Equal(id, account.StreamId);
		Assert.Equal("ada@x.com", account.Email);
		Assert.True(account.Delete());
		Assert.True(account.IsDeleted);
		Assert.False(account.Delete());
		Assert.Equal(2, account.GetUncommittedEvents().Count);
	}
}
