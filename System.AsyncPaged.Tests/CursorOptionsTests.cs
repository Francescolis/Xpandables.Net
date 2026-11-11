using System.Linq.Expressions;

namespace System.AsyncPaged.Tests;

/// <summary>The cursor options and their builder.</summary>
public sealed class CursorOptionsTests
{
	private sealed record Item(int Id, int Group);

	[Fact]
	public void Create_IsAUniqueForwardExclusiveKey()
	{
		CursorOptions<Item> options = CursorOptions.Create<Item, int>(i => i.Id, i => i.Id);

		Assert.Equal(
			(CursorDirection.Forward, false, true, (LambdaExpression?)null, (ContinuationToken?)null, typeof(int)),
			(options.Direction, options.IsInclusive, options.IsUnique, options.TieBreakerSelector, options.AppliedToken, options.CursorType));
		Assert.Equal("i => i.Id", options.KeySelector.ToString());
	}

	[Fact]
	public void Create_NullArguments_Throw()
	{
		Assert.Throws<ArgumentNullException>(() => CursorOptions.Create<Item, int>(null!, i => i.Id));
		Assert.Throws<ArgumentNullException>(() => CursorOptions.Create<Item, int>(i => i.Id, null!));
	}

	[Fact]
	public void Builder_SetsEverything()
	{
		ContinuationToken applied = ContinuationToken.ForCursor("3", "7");

		CursorOptions<Item> options = CursorOptions.For<Item>()
			.WithKey(i => i.Group, i => i.Group)
			.ThenBy(i => i.Id, i => i.Id)
			.Backward()
			.Inclusive()
			.WithAppliedToken(applied)
			.Build();

		Assert.Equal((CursorDirection.Backward, true, false, (ContinuationToken?)applied), (options.Direction, options.IsInclusive, options.IsUnique, options.AppliedToken));
		Assert.Equal("i => i.Id", options.TieBreakerSelector!.ToString());
	}

	[Fact]
	public void Builder_DirectionMethods()
	{
		CursorOptionsBuilder<Item, int> builder = CursorOptions.For<Item>().WithKey(i => i.Id, i => i.Id).Unique();

		Assert.Equal(CursorDirection.Backward, builder.Backward().Build().Direction);
		Assert.Equal(CursorDirection.Forward, builder.Backward().Forward().Build().Direction);
		Assert.Equal(CursorDirection.Backward, builder.WithDirection(CursorDirection.Backward).Build().Direction);
	}

	[Fact]
	public void Builder_ConvertsImplicitly_AndThroughToCursorOptions()
	{
		CursorOptionsBuilder<Item, int> builder = CursorOptions.For<Item>().WithKey(i => i.Id, i => i.Id).Unique();
		CursorOptions<Item> converted = builder;

		Assert.True(converted.IsUnique);
		Assert.True(builder.ToCursorOptions().IsUnique);
	}

	[Fact]
	public void Builder_NullArguments_Throw()
	{
		CursorOptionsBuilder<Item, int> builder = CursorOptions.For<Item>().WithKey(i => i.Id, i => i.Id);

		Assert.Throws<ArgumentNullException>(() => CursorOptions.For<Item>().WithKey<int>(null!, i => i.Id));
		Assert.Throws<ArgumentNullException>(() => CursorOptions.For<Item>().WithKey(i => i.Id, null!));
		Assert.Throws<ArgumentNullException>(() => builder.ThenBy<int>(null!, i => i.Group));
		Assert.Throws<ArgumentNullException>(() => builder.ThenBy(i => i.Group, null!));
		Assert.Throws<ArgumentNullException>(() => builder.WithFormatter(null!));
		Assert.Throws<ArgumentNullException>(() => builder.WithParser(null!));
	}

	[Fact]
	public void Builder_Default_IsRefused() =>
		Assert.Throws<InvalidOperationException>(() => default(CursorOptionsBuilder<Item, int>).Build());

	[Fact]
	public void WithAppliedToken_ReturnsACopy()
	{
		CursorOptions<Item> options = CursorOptions.Create<Item, int>(i => i.Id, i => i.Id);

		CursorOptions<Item> applied = options.WithAppliedToken(ContinuationToken.ForCursor("5"));

		Assert.Null(options.AppliedToken);
		Assert.Equal(ContinuationToken.ForCursor("5"), applied.AppliedToken);
	}

	[Fact]
	public void FormatToken_IsTheKeyAndTieBreakerOfTheRow()
	{
		CursorOptions<Item> options = CursorOptions.For<Item>().WithKey(i => i.Group, i => i.Group).ThenBy(i => i.Id, i => i.Id).Build();

		Assert.Equal(ContinuationToken.ForCursor("3", "7"), options.ParseToken(options.FormatToken(new Item(7, 3))));
	}
}
