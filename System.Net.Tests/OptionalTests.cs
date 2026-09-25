using System.Optionals;

namespace System.Net.Tests;

public sealed class OptionalTests
{
	[Fact]
	public void Default_IsEmpty() => AssertEmpty(default(Optional<string>), "x");

	[Fact]
	public void Empty_IsEmpty() => AssertEmpty(Optional.Empty<string>(), "x");

	[Fact]
	public void Some_WithNull_IsEmpty() => AssertEmpty(Optional.Some<string?>(null), "x");

	[Fact]
	public void Map_ReturningNull_IsEmpty()
	{
		Optional<string?> mapped = Optional.Some<string?>("a").Map(static _ => (string?)null);

		AssertEmpty(mapped, "x");
	}

	[Fact]
	public void Bind_ReturningNull_IsEmpty()
	{
		Optional<string?> bound = Optional.Some("a").Bind(static _ => (string?)null);

		AssertEmpty(bound, "x");
	}

	[Fact]
	public void Some_WithValueTypeDefault_IsNotEmpty()
	{
		Optional<int> zero = Optional.Some(0);

		Assert.True(zero.IsNotEmpty);
		Assert.Equal(0, zero.Value);
		Assert.Equal(0, zero.GetValueOrDefault(5));
		Assert.Equal(0, zero.GetValueOrDefault(() => 5));
	}

	[Fact]
	public void Some_WithValue_ReturnsValue()
	{
		Optional<string> some = Optional.Some("a");

		Assert.True(some.IsNotEmpty);
		Assert.Equal("a", some.Value);
		Assert.Equal("a", some.GetValueOrDefault("x"));
		Assert.Equal("a", some.GetValueOrDefault(() => "x"));
	}

	private static void AssertEmpty<T>(Optional<T> optional, T fallback)
	{
		Assert.True(optional.IsEmpty);
		Assert.False(optional.IsNotEmpty);
		Assert.Throws<InvalidOperationException>(() => optional.Value);
		Assert.Equal(fallback, optional.GetValueOrDefault(fallback));
		Assert.Equal(fallback, optional.GetValueOrDefault(() => fallback));
		Assert.Empty(optional);
	}
}
