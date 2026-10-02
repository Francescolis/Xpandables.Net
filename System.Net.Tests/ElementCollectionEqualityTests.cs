using System.Collections;

namespace System.Net.Tests;

public sealed class ElementCollectionEqualityTests
{
	[Fact]
	public void Equals_DifferentCounts_ReturnsFalse()
	{
		ElementCollection one = [new ElementEntry("a", "1")];
		ElementCollection two = [new ElementEntry("a", "1"), new ElementEntry("b", "2")];

		Assert.False(one.Equals(two));
		Assert.False(two.Equals(one));
		Assert.True(one != two);
	}

	[Fact]
	public void Equals_SameEntries_ReturnsTrue()
	{
		ElementCollection one = [new ElementEntry("a", "1"), new ElementEntry("b", "2")];
		ElementCollection two = [new ElementEntry("a", "1"), new ElementEntry("b", "2")];

		Assert.True(one.Equals(two));
		Assert.True(one == two);
	}
}
