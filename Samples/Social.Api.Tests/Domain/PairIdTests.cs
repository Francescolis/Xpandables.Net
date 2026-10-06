using Social.Api.Domain;

namespace Social.Api.Tests.Domain;

public sealed class PairIdTests
{
	[Fact]
	public void SamePair_EitherOrder_SameId()
	{
		Guid a = Guid.CreateVersion7(), b = Guid.CreateVersion7();

		Assert.Equal(PairId.For(a, b), PairId.For(b, a));
		Assert.NotEqual(Guid.Empty, PairId.For(a, b));
	}

	[Fact]
	public void DifferentPairs_DifferentIds() =>
		Assert.NotEqual(
			PairId.For(Guid.CreateVersion7(), Guid.CreateVersion7()),
			PairId.For(Guid.CreateVersion7(), Guid.CreateVersion7()));

	[Fact]
	public void Id_IsAVersion5Uuid() =>
		Assert.Equal(5, PairId.For(Guid.CreateVersion7(), Guid.CreateVersion7()).Version);
}
