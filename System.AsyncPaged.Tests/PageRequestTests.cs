namespace System.AsyncPaged.Tests;

/// <summary>Page requests (spec D3): the page size defaulted and clamped, a size of zero or less refused, the token read.</summary>
public sealed class PageRequestTests
{
	private static readonly PaginationLimits s_limits = new() { MaxPageSize = 100, DefaultPageSize = 20 };

	[Theory]
	[InlineData(null, 20)]
	[InlineData(1, 1)]
	[InlineData(100, 100)]
	[InlineData(101, 100)]
	[InlineData(int.MaxValue, 100)]
	public void PageSize_IsDefaultedAndClamped(int? requested, int expected) =>
		Assert.Equal(expected, Pagination.FromRequest(requested, null, s_limits).PageSize);

	[Theory] // a size of zero or less is the client's error (400), never a Take() that fails with 500
	[InlineData(0)]
	[InlineData(-1)]
	public void PageSize_ZeroOrNegative_IsAPageSizeOutOfRangeException(int requested)
	{
		PageSizeOutOfRangeException exception = Assert.Throws<PageSizeOutOfRangeException>(() => Pagination.FromRequest(requested, null, s_limits));

		Assert.IsAssignableFrom<ArgumentOutOfRangeException>(exception);
		Assert.Equal("pageSize", exception.ParamName);
		Assert.Equal(requested, exception.ActualValue);
	}

	[Fact]
	public void DefaultLimits_Are1000And50()
	{
		var limits = new PaginationLimits();

		Assert.Equal((1000, 50), (limits.MaxPageSize, limits.DefaultPageSize));
		Assert.Equal(50, Pagination.FromRequest(null, null, limits).PageSize);
		Assert.Equal(1000, Pagination.FromRequest(5000, null, limits).PageSize);
	}

	[Theory]
	[InlineData(0, 10)]
	[InlineData(10, 0)]
	[InlineData(10, 11)]
	public void InvalidLimits_AreAnArgumentException(int max, int defaultSize) =>
		Assert.Throws<ArgumentException>(() => Pagination.FromRequest(null, null, new PaginationLimits { MaxPageSize = max, DefaultPageSize = defaultSize }));

	[Fact]
	public void NullLimits_Throws() => Assert.Throws<ArgumentNullException>(() => Pagination.FromRequest(10, null, null!));

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	public void NoToken_IsTheFirstPage(string? token)
	{
		PageRequest page = Pagination.FromRequest(10, token, s_limits);

		Assert.Null(page.Token);
		Assert.Equal(0, page.GetOffset());
	}

	[Fact]
	public void OffsetToken_GivesTheOffset()
	{
		PageRequest page = Pagination.FromRequest(10, ContinuationToken.ForOffset(30).Format(), s_limits);

		Assert.Equal((10, 30), (page.PageSize, page.GetOffset()));
	}

	[Fact] // the public constructor accepts a default token: it positions no page
	public void DefaultToken_IsACursorTokenException_ThatSaysItHasNoPosition()
	{
		CursorTokenException exception = Assert.Throws<CursorTokenException>(() => new PageRequest(10, default(ContinuationToken)).GetOffset());

		Assert.Contains("no position", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void MalformedToken_IsACursorTokenException() =>
		Assert.Throws<CursorTokenException>(() => Pagination.FromRequest(10, "offset:30", s_limits));

	[Fact]
	public void SignedToken_IsVerified()
	{
		var protector = new HmacCursorTokenProtector(new byte[32]);

		Assert.Equal(30, Pagination.FromRequest(10, ContinuationToken.ForOffset(30).Format(protector), s_limits, protector).GetOffset());
		Assert.Throws<CursorTokenException>(() => Pagination.FromRequest(10, ContinuationToken.ForOffset(30).Format(), s_limits, protector));
	}

	[Fact]
	public void CursorToken_HasNoOffset()
	{
		PageRequest page = Pagination.FromRequest(10, ContinuationToken.ForCursor("5").Format(), s_limits);

		Assert.Equal(ContinuationTokenKind.Cursor, page.Token!.Value.Kind);
		Assert.Throws<CursorTokenException>(() => page.GetOffset());
	}

	[Fact]
	public void OffsetBeyondInt32_HasNoOffset()
	{
		PageRequest page = Pagination.FromRequest(10, ContinuationToken.ForOffset((long)int.MaxValue + 1).Format(), s_limits);

		Assert.Throws<CursorTokenException>(() => page.GetOffset());
	}

	[Fact]
	public void OffsetOfInt32MaxValue_IsTheOffset()
	{
		PageRequest page = Pagination.FromRequest(10, ContinuationToken.ForOffset(int.MaxValue).Format(), s_limits);

		Assert.Equal(int.MaxValue, page.GetOffset());
	}

	[Fact]
	public void DefaultEqualToMax_IsValid() =>
		Assert.Equal(7, Pagination.FromRequest(null, null, new PaginationLimits { MaxPageSize = 7, DefaultPageSize = 7 }).PageSize);

	[Fact]
	public void EveryConstructor_HasTheParamNamePageSize()
	{
		var inner = new InvalidOperationException();

		Assert.All(
			new PageSizeOutOfRangeException[]
			{
				new(),
				new("message"),
				new("message", inner),
				new(-3)
			},
			exception => Assert.Equal("pageSize", exception.ParamName));
	}
}
