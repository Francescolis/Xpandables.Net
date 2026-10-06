using System.Collections;
using System.Net;
using System.Reflection;
using System.Results;

namespace System.Net.Tests;

/// <summary>
/// A result mapped keeps what it carries; a result converted or filled creates no collection it does not need.
/// </summary>
public sealed class ResultCopyTests
{
	private static object? Field(Result result, string name) =>
		typeof(Result).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(result);

	[Fact]
	public void Map_OfASuccess_KeepsItsStatusTextsLocationHeadersAndExtensions()
	{
		var location = new Uri("/orders/7", UriKind.Relative);
		Result<int> created = Result.Success(7, HttpStatusCode.Created);
		created.WithTitle("Created").WithDetail("Order 7").WithLocation(location).WithHeader("h", "v").WithExtension("x", "y");

		Result<string> mapped = created.Map(static id => $"order-{id}");

		Assert.Equal("order-7", mapped.Value);
		Assert.Equal(HttpStatusCode.Created, mapped.StatusCode);
		Assert.Equal("Created", mapped.Title);
		Assert.Equal("Order 7", mapped.Detail);
		Assert.Same(location, mapped.Location);
		Assert.Equal("v", mapped.Headers["h"]!.Values.ToString());
		Assert.Equal("y", mapped.Extensions["x"]!.Values.ToString());

		// Independent collections: the mapped result's own.
		mapped.Headers.Add("h2", "w");
		Assert.False(created.Headers.ContainsKey("h2"));
	}

	[Fact]
	public void Map_ToNull_IsNull()
	{
		Result<string?> mapped = Result.Success("seven").Map(static string? (_) => null);

		Assert.Null(mapped.Value);
		Assert.True(mapped.IsSuccess);
	}

	[Fact]
	public void Map_OfASuccessWithoutCollections_CreatesNone()
	{
		Result<string> mapped = Result.Success(7).Map(static id => id.ToString(Globalization.CultureInfo.InvariantCulture));

		Assert.Null(Field(mapped, "_errors"));
		Assert.Null(Field(mapped, "_headers"));
		Assert.Null(Field(mapped, "_extensions"));
	}

	[Fact]
	public void Map_OfAFailure_CopiesItsErrorsOnce()
	{
		Result<int> failure = Result.Failure<int>(HttpStatusCode.Conflict);
		failure.WithError("name", "taken").WithError("email", "invalid");
		long least = long.MaxValue;
		Result<string> mapped = null!;
		for (int round = 0; round < 5; round++)
		{
			long before = GC.GetAllocatedBytesForCurrentThread();
			mapped = failure.Map(static id => id.ToString(Globalization.CultureInfo.InvariantCulture));
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
		}

		Assert.Equal(HttpStatusCode.Conflict, mapped.StatusCode);
		Assert.Equal(2, mapped.Errors.Count);
		Assert.InRange(least, 1, 360);
	}

	[Fact]
	public void WithCollections_FromAnEmptySource_CreateNothing()
	{
		Result result = Result.Failure()
			.WithErrors(new ElementCollection())
			.WithHeaders(new ElementCollection())
			.WithExtensions(new ElementCollection());

		Assert.Null(Field(result, "_errors"));
		Assert.Null(Field(result, "_headers"));
		Assert.Null(Field(result, "_extensions"));
	}

	[Fact]
	public void ResultException_WithoutCollections_BecomesAResultWithoutCollections()
	{
		var source = Result.Failure(HttpStatusCode.Conflict);
		Result result = new ResultException(source).ToResult();

		Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
		Assert.Null(Field(result, "_errors"));
		Assert.Null(Field(result, "_headers"));
		Assert.Null(Field(result, "_extensions"));
		Assert.Null(Field(source, "_errors"));
	}

	[Fact]
	public void ResultException_WithCollections_KeepsThem()
	{
		Result source = Result.Failure(HttpStatusCode.Conflict).WithError("name", "taken").WithHeader("h", "v").WithExtension("x", "y");

		Result result = new ResultException(source).ToResult();

		Assert.Equal(("taken", "v", "y"), (result.Errors["name"]!.Values.ToString(), result.Headers["h"]!.Values.ToString(), result.Extensions["x"]!.Values.ToString()));
	}
}
