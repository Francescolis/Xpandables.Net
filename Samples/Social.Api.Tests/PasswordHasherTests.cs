using Social.Api.Security;

namespace Social.Api.Tests;

public sealed class PasswordHasherTests
{
	[Fact]
	public void Hash_VerifiesTheSamePassword_RefusesAnother_AndIsSalted()
	{
		string hash = PasswordHasher.Hash("Passw0rd!");

		Assert.True(PasswordHasher.Verify("Passw0rd!", hash));
		Assert.False(PasswordHasher.Verify("passw0rd!", hash));
		Assert.False(PasswordHasher.Verify("Passw0rd!", "not-a-hash"));
		Assert.NotEqual(hash, PasswordHasher.Hash("Passw0rd!"));
	}
}
