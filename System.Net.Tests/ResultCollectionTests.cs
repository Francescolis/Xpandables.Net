using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Results;

namespace System.Net.Tests;

/// <summary>
/// A result creates its errors, headers and extensions when they are first used: an empty one costs nothing, and behaves
/// as an empty collection everywhere.
/// </summary>
public sealed class ResultCollectionTests
{
	[Fact]
	public void Success_CostsTheResultAlone()
	{
		long least = long.MaxValue;
		for (int round = 0; round < 5; round++)
		{
			long before = GC.GetAllocatedBytesForCurrentThread();
			Result<string> result = Result.Success("v", HttpStatusCode.OK);
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
			Assert.True(result.IsSuccess);
		}

		Assert.InRange(least, 1, 160);
	}

	[Fact]
	public void CollectionReadButEmpty_EqualsOneNeverCreated()
	{
		Result<string> read = Result.Success("v");
		_ = read.Errors.Count;
		_ = read.Headers.Count;
		_ = read.Extensions.Count;
		Result<string> untouched = Result.Success("v");

		Assert.Equal(untouched, read);
		Assert.Equal(untouched.GetHashCode(), read.GetHashCode());
		Assert.Empty(untouched.Errors);
	}

	[Fact]
	public void FirstAdditions_FromManyThreads_KeepEveryEntry()
	{
		for (int round = 0; round < 50; round++)
		{
			Result result = Result.Failure(HttpStatusCode.BadRequest);
			Parallel.For(0, 16, i => result.Headers.Add($"h{i}", "v"));

			Assert.Equal(16, result.Headers.Count);
		}
	}

	[Fact]
	public void ToResult_CopiesTheEntries_AndTheCopiesAreIndependent()
	{
		Result source = Result.Failure(HttpStatusCode.Conflict).WithError("name", "taken").WithHeader("x", "1");

		Result<string> converted = source.ToResult<string>();
		converted.Headers.Add("y", "2");
		Result<string> empty = Result.Success().ToResult<string>();

		Assert.Equal("taken", Assert.Single(converted.Errors).Values.ToString());
		Assert.Single(source.Headers);
		Assert.Equal(2, converted.Headers.Count);
		Assert.Empty(empty.Errors);
		Assert.Empty(empty.Extensions);
	}

	[Fact]
	public void Merge_KeepsTheEntriesOfBoth()
	{
		Result left = Result.Failure(HttpStatusCode.BadRequest).WithError("a", "1");
		Result right = Result.Failure(HttpStatusCode.BadRequest).WithExtension("b", "2");

		Result merged = left.Merge(right, MergeStrategy.Concat);

		Assert.Single(merged.Errors);
		Assert.Single(merged.Extensions);
		Assert.Empty(merged.Headers);
	}

	[Fact]
	public void HasCollections_TellWithoutCreating()
	{
		Result empty = Result.Success();
		long least = long.MaxValue;
		for (int round = 0; round < 5; round++)
		{
			long before = GC.GetAllocatedBytesForCurrentThread();
			bool any = empty.HasHeaders || empty.HasErrors || empty.HasExtensions;
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
			Assert.False(any);
		}

		Assert.Equal(0, least);

		_ = empty.Headers.Count;
		Assert.False(empty.HasHeaders);

		Result full = Result.Failure().WithHeader("h", "1").WithError("e", "2").WithExtension("x", "3");
		Assert.True(full.HasHeaders);
		Assert.True(full.HasErrors);
		Assert.True(full.HasExtensions);
	}

	[Fact]
	public void ValidationFailure_IsTitledAsAspNetCoreTitlesIt()
	{
		Result fromResults = new[] { new ValidationResult("required", ["Name"]) }.ToResult();
		Result fromException = new ValidationException(new ValidationResult("required", ["Name"]), null, null).ToResult();
		Result fromAnyException = ((Exception)new ValidationException(new ValidationResult("required", ["Name"]), null, null)).ToResult();

		Assert.Equal("One or more validation errors occurred.", fromResults.Title);
		Assert.Equal("One or more validation errors occurred.", fromException.Title);
		Assert.Equal("One or more validation errors occurred.", fromAnyException.Title);
	}

	[Fact]
	public void Exception_WithoutInnerOrJson_CostsTheResultAlone()
	{
		Exception boom = new InvalidOperationException("boom");
		long least = long.MaxValue;
		for (int round = 0; round < 5; round++)
		{
			long before = GC.GetAllocatedBytesForCurrentThread();
			Result result = boom.ToResult();
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
			Assert.False(result.HasErrors);
			Assert.Same(boom, result.Exception);
		}

		Assert.InRange(least, 1, 200);
	}

	[Fact]
	public void Exception_InnerJsonErrors_AreStillCollected()
	{
		Exception wrapped = new InvalidOperationException("outer", new InvalidOperationException("""{"errors":{"name":["taken"]}}"""));

		Result result = wrapped.ToResult();

		Assert.True(result.HasErrors);
	}

	[Fact] // a result is an outcome, not a payload: the library declares no JSON metadata for it
	public void Result_IsNotAJsonContract()
	{
		Type[] contexts = [.. typeof(Result).Assembly.GetTypes()
			.Where(static type => type.IsSubclassOf(typeof(System.Text.Json.Serialization.JsonSerializerContext)))];

		Assert.NotEmpty(contexts);
		Assert.DoesNotContain(
			contexts.SelectMany(static context => context.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)),
			static property => property.PropertyType.IsGenericType
				&& property.PropertyType.GetGenericArguments()[0] is { } type
				&& (type == typeof(Result) || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Result<>))));
	}

	[Fact]
	public void ProblemDetails_RepeatedExactKey_TakesTheLast()
	{
		Result result = """{"title":"first","Title":"other","title":"last","status":409}""".ToResult();

		Assert.Equal("last", result.Title);
	}

	[Fact]
	public void ProblemDetails_TakesAnExactKeyOverAnotherCasing_AndReadsAnyCasing()
	{
		Result exactLater = """{"Title":"other","title":"exact","Status":409,"DETAIL":"d","code":"X1","errors":{"name":["taken"]}}""".ToResult();

		Assert.Equal("exact", exactLater.Title);
		Assert.Equal(HttpStatusCode.Conflict, exactLater.StatusCode);
		Assert.Equal("d", exactLater.Detail);
		Assert.Equal("X1", Assert.Single(exactLater.Extensions).Values.ToString());
		Assert.Equal("taken", Assert.Single(exactLater.Errors).Values.ToString());
	}
}
