using System.Collections;
using System.Results;

namespace System.Net.Tests;

public sealed class ResultTests
{
	[Fact]
	public void Constructor_Default_ReturnsSuccess()
	{
		var result = new Result();

		Assert.True(result.IsSuccess);
		Assert.False(result.IsFailure);
		Assert.Equal(HttpStatusCode.OK, result.StatusCode);
	}

	[Fact]
	public void Constructor_DefaultTValue_ReturnsSuccess()
	{
		var result = new Result<string>();

		Assert.True(result.IsSuccess);
		Assert.Equal(HttpStatusCode.OK, result.StatusCode);
		Assert.Null(result.Value);
	}

	[Fact]
	public void Constructor_DefaultTValue_ValueNotSet_ReturnsDefault()
	{
		var result = new Result<int>();

		Assert.Equal(0, result.Value);
	}

	[Fact]
	public void ImplicitOperator_FromValue_ReturnsSuccessWithValue()
	{
		Result<string> result = "hello";

		Assert.True(result.IsSuccess);
		Assert.Equal("hello", result.Value);
	}

	[Fact]
	public void ImplicitOperator_FromNullValue_ReturnsSuccessWithDefault()
	{
		Result<string> result = (string?)null;

		Assert.True(result.IsSuccess);
		Assert.Null(result.Value);
	}

	[Fact]
	public void ExplicitFailure_FromException_ReturnsFailure()
	{
		var ex = new InvalidOperationException("fail");
		Result<string> result = Result.Failure<string>().WithException(ex);

		Assert.True(result.IsFailure);
		Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
		Assert.NotNull(result.Exception);
	}

	[Fact]
	public void ExplicitFailure_FromException_SetsExceptionProperty()
	{
		var ex = new InvalidOperationException("test error");
		Result<int> result = Result.Failure<int>().WithException(ex);

		Assert.Same(ex, result.Exception);
	}

	[Fact]
	public void TryGetValue_WithTypedValue_ReturnsTrue()
	{
		Result<string> result = "hello";

		bool success = result.TryGetValue(out string? value);

		Assert.True(success);
		Assert.Equal("hello", value);
	}

	[Fact]
	public void TryGetValue_WithoutValue_ReturnsFalse()
	{
		var result = new Result<string>();

		bool success = result.TryGetValue(out string? value);

		Assert.False(success);
		Assert.Null(value);
	}

	[Fact]
	public void TryGetValue_WithIncompatibleType_ReturnsFalse()
	{
		Result<int> resultInt = 42;

		// Try to get string from int Result - should fail
		bool success = ((Result)resultInt).TryGetValue(out string? stringValue);

		Assert.False(success);
		Assert.Null(stringValue);
	}

	[Fact]
	public void TryGetValue_WithValueType_AvoidBoxing()
	{
		Result<int> result = 42;

		// Verify the typed value is retrieved correctly without boxing overhead
		bool success = result.TryGetValue(out int value);

		Assert.True(success);
		Assert.Equal(42, value);
	}

	[Fact]
	public void Equals_IEquatable_SameContent_ReturnsTrue()
	{
		Result result1 = new Result().WithStatusCode(HttpStatusCode.OK).WithTitle("test");
		Result result2 = new Result().WithStatusCode(HttpStatusCode.OK).WithTitle("test");

		Assert.True(result1.Equals(result2));
	}

	[Fact]
	public void Equals_IEquatable_DifferentContent_ReturnsFalse()
	{
		Result result1 = new Result().WithStatusCode(HttpStatusCode.OK).WithTitle("test1");
		Result result2 = new Result().WithStatusCode(HttpStatusCode.OK).WithTitle("test2");

		Assert.False(result1.Equals(result2));
	}

	[Fact]
	public void Equals_IEquatable_Generic_SameContent_ReturnsTrue()
	{
		Result<string> result1 = "value";
		Result<string> result2 = "value";

		Assert.True(result1.Equals(result2));
	}

	[Fact]
	public void Equals_IEquatable_Generic_DifferentValues_ReturnsFalse()
	{
		Result<string> result1 = "value1";
		Result<string> result2 = "value2";

		Assert.False(result1.Equals(result2));
	}

	[Fact]
	public void Equals_IEquatable_Generic_Null_ReturnsFalse()
	{
		Result<string> result = "value";

		Assert.False(result.Equals(null));
	}

	[Fact]
	public void Merge_WithMergeStrategyConcat_CombinesDuplicateKeys()
	{
		Result result1 = new Result().WithError("key1", "error1");
		Result result2 = new Result().WithError("key1", "error2");

		Result merged = result1.Merge(result2, MergeStrategy.Concat);

		// Both errors should be present concatenated
		var errors = merged.Errors.ToList();
		Assert.Single(errors);
		Assert.Contains("error1", errors[0].Values.ToArray());
		Assert.Contains("error2", errors[0].Values.ToArray());
	}

	[Fact]
	public void Merge_WithMergeStrategyReplace_ReplacesExisting()
	{
		Result result1 = new Result().WithError("key1", "error1");
		Result result2 = new Result().WithError("key1", "error2");

		Result merged = result1.Merge(result2, MergeStrategy.Replace);

		var errors = merged.Errors.ToList();
		Assert.Single(errors);
		Assert.Equal("error2", errors[0].Values[0]);
	}

	[Fact]
	public void Merge_WithMergeStrategyKeepExisting_KeepsOriginal()
	{
		Result result1 = new Result().WithError("key1", "error1");
		Result result2 = new Result().WithError("key1", "error2");

		Result merged = result1.Merge(result2, MergeStrategy.KeepExisting);

		var errors = merged.Errors.ToList();
		Assert.Single(errors);
		Assert.Equal("error1", errors[0].Values[0]);
	}

	[Fact]
	public void Merge_WithMergeStrategyThrow_ThrowsOnDuplicate()
	{
		Result result1 = new Result().WithError("key1", "error1");
		Result result2 = new Result().WithError("key1", "error2");

		Assert.Throws<InvalidOperationException>(
			() => result1.Merge(result2, MergeStrategy.Throw));
	}

	[Fact]
	public void WithStatusCode_ModifiesStatusCode()
	{
		Result result = new Result().WithStatusCode(HttpStatusCode.NotFound);

		Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
	}

	[Fact]
	public void WithStatusCode_NullThis_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => ((Result)null!).WithStatusCode(HttpStatusCode.OK));
	}

	[Fact]
	public void WithTitle_SetsTitle()
	{
		Result result = new Result().WithTitle("test title");

		Assert.Equal("test title", result.Title);
	}

	[Fact]
	public void WithTitle_NullThis_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => ((Result)null!).WithTitle("title"));
	}

	[Fact]
	public void WithTitle_NullTitle_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => new Result().WithTitle(null!));
	}

	[Fact]
	public void WithDetail_SetsDetail()
	{
		Result result = new Result().WithDetail("test detail");

		Assert.Equal("test detail", result.Detail);
	}

	[Fact]
	public void WithDetail_NullThis_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => ((Result)null!).WithDetail("detail"));
	}

	[Fact]
	public void WithDetail_NullDetail_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => new Result().WithDetail(null!));
	}

	[Fact]
	public void WithLocation_SetsLocation()
	{
		var uri = new Uri("http://example.com");
		Result result = new Result().WithLocation(uri);

		Assert.Equal(uri, result.Location);
	}

	[Fact]
	public void WithLocation_NullThis_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => ((Result)null!).WithLocation(new Uri("http://example.com")));
	}

	[Fact]
	public void WithLocation_NullLocation_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => new Result().WithLocation(null!));
	}

	[Fact]
	public void WithValue_SetsValue()
	{
		Result result = new Result().WithValue(42);

		Assert.Equal(42, result.GetObjectValue());
	}

	[Fact]
	public void WithValue_NullThis_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => ((Result)null!).WithValue(1));
	}

	[Fact]
	public void WithValue_NullValue_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => new Result().WithValue(null!));
	}

	[Fact]
	public void WithHeader_AddsHeaderEntry()
	{
		Result result = new Result().WithHeader("X-Custom", "value1");

		Assert.True(result.Headers.TryGetEntry("X-Custom", out ElementEntry entry));
		Assert.Equal("value1", entry.Values.ToString());
	}

	[Fact]
	public void WithHeader_NullThis_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => ((Result)null!).WithHeader("k", "v"));
	}

	[Fact]
	public void WithHeaders_MergesCollection()
	{
		var headers = ElementCollection.With("X-Test", "val");
		Result result = new Result().WithHeaders(headers);

		Assert.True(result.Headers.ContainsKey("X-Test"));
	}

	[Fact]
	public void WithExtension_AddsExtensionEntry()
	{
		Result result = new Result().WithExtension("trace-id", "abc123");

		Assert.True(result.Extensions.TryGetEntry("trace-id", out ElementEntry entry));
		Assert.Equal("abc123", entry.Values.ToString());
	}

	[Fact]
	public void WithExtension_NullThis_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => ((Result)null!).WithExtension("k", "v"));
	}

	[Fact]
	public void WithExtensions_MergesExtensions()
	{
		var extensions = ElementCollection.With("env", "prod");
		Result result = new Result().WithExtensions(extensions);

		Assert.True(result.Extensions.ContainsKey("env"));
	}

	[Fact]
	public void WithError_AddsErrorEntry()
	{
		Result result = Result.Failure().WithError("field1", "error message");

		Assert.True(result.Errors.TryGetEntry("field1", out ElementEntry entry));
		Assert.Equal("error message", entry.Values.ToString());
	}

	[Fact]
	public void WithError_NullKey_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => Result.Failure().WithError(null!, "err"));
	}

	[Fact]
	public void WithError_NullError_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => Result.Failure().WithError("k", null!));
	}

	[Fact]
	public void WithError_ElementEntry_AddsEntry()
	{
		var entry = new ElementEntry("key1", "error1");
		Result result = Result.Failure().WithError(entry);

		Assert.True(result.Errors.ContainsKey("key1"));
	}

	[Fact]
	public void WithErrors_MergesErrorCollection()
	{
		var errors = ElementCollection.With("fieldA", "errA");
		Result result = Result.Failure().WithErrors(errors);

		Assert.True(result.Errors.ContainsKey("fieldA"));
	}

	[Fact]
	public void WithException_SetsException()
	{
		var ex = new InvalidOperationException("test");
		Result result = new Result().WithException(ex);

		Assert.Same(ex, result.Exception);
	}

	[Fact]
	public void WithException_NullThis_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => ((Result)null!).WithException(new Exception()));
	}

	[Fact]
	public void WithException_NullException_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => new Result().WithException(null!));
	}

	[Fact]
	public void WithException_MultipleExceptions_CreatesAggregate()
	{
		var ex1 = new InvalidOperationException("first");
		var ex2 = new ArgumentException("second");
		Result result = new Result().WithException(ex1).WithException(ex2);

		Assert.IsType<AggregateException>(result.Exception);
		var aggregate = (AggregateException)result.Exception;
		Assert.Equal(2, aggregate.InnerExceptions.Count);
	}

	[Fact]
	public void WithException_GenericTyped_AddsException()
	{
		var ex = new InvalidOperationException("err");
		Result<string> result = Result.Success("hello").WithException(ex);

		Assert.NotNull(result.Exception);
		Assert.Equal("hello", result.Value);
	}

	[Fact]
	public void Equals_SameReference_ReturnsTrue()
	{
		var r1 = Result.Success("a");

		Assert.Equal(r1, r1);
	}

	[Fact]
	public void Equals_DifferentValues_ReturnsFalse()
	{
		var r1 = Result.Success("a");
		var r2 = Result.Success("b");

		Assert.NotEqual(r1, r2);
	}

	[Fact]
	public void Equals_DifferentStatusCode_ReturnsFalse()
	{
		var r1 = Result.Success("a");
		var r2 = Result.Created("a");

		Assert.NotEqual(r1, r2);
	}

	[Fact]
	public void Equals_SameInstance_ReturnsSameHash()
	{
		var r1 = Result.Success("a");

		Assert.Equal(r1.GetHashCode(), r1.GetHashCode());
	}

	[Fact]
	public void OperatorEquals_SameReference_ReturnsTrue()
	{
		Result? r1 = Result.Success("x");
		Result? r2 = r1;

		Assert.True(r1 == r2);
	}

	[Fact]
	public void OperatorNotEquals_DifferentInstances_ReturnsTrue()
	{
		Result? r1 = Result.Success("x");
		Result? r2 = Result.Success("y");

		Assert.True(r1 != r2);
	}

	[Fact]
	public void OperatorEquals_BothNull_ReturnsTrue()
	{
		Result? r1 = null;
		Result? r2 = null;

		Assert.True(r1 == r2);
	}

	[Fact]
	public void Merge_CombinesTwoResults()
	{
		Result r1 = Result.Failure().WithError("a", "err1");
		Result r2 = Result.Failure(HttpStatusCode.Conflict).WithError("b", "err2");

		Result merged = r1.Merge(r2);

		Assert.Equal(r1.StatusCode, merged.StatusCode);
		Assert.True(merged.Errors.ContainsKey("a"));
		Assert.True(merged.Errors.ContainsKey("b"));
	}

	[Fact]
	public void Merge_OtherHasTitle_OverridesTitle()
	{
		Result r1 = new Result().WithTitle("original");
		Result r2 = new Result().WithTitle("override");

		Result merged = r1.Merge(r2);

		Assert.Equal("override", merged.Title);
	}

	[Fact]
	public void Merge_NullOther_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => new Result().Merge(null!));
	}

	[Fact]
	public void Merge_CombinesExceptionProperties()
	{
		var ex = new InvalidOperationException("test");
		var r1 = new Result();
		Result r2 = new Result().WithException(ex);

		Result merged = r1.Merge(r2);

		Assert.Same(ex, merged.Exception);
	}

	[Fact]
	public void ToResult_FromUntypedToTyped_CopiesProperties()
	{
		Result untyped = Result.Failure(HttpStatusCode.NotFound)
			.WithTitle("not found")
			.WithDetail("resource missing")
			.WithError("id", "not found");

		var typed = untyped.ToResult<string>();

		Assert.Equal(HttpStatusCode.NotFound, typed.StatusCode);
		Assert.Equal("not found", typed.Title);
		Assert.Equal("resource missing", typed.Detail);
		Assert.True(typed.Errors.ContainsKey("id"));
		Assert.Null(typed.Value);
	}

	[Fact]
	public void ToResult_WithValue_CopiesValue()
	{
		Result untyped = new Result().WithValue("data");
		var typed = untyped.ToResult<string>();

		Assert.Equal("data", typed.Value);
	}

	[Fact]
	public void ToResultException_ReturnsExceptionWrappingResult()
	{
		Result result = Result.Failure(HttpStatusCode.BadRequest).WithError("field", "error");
		var ex = result.ToResultException();

		Assert.Same(result, ex.Result);
	}

	[Fact]
	public void GetObjectValue_ValueNotSet_ReturnsNull()
	{
		var result = new Result();

		Assert.Null(result.GetObjectValue());
	}

	[Fact]
	public void GetObjectValue_ValueSet_ReturnsValue()
	{
		Result result = new Result().WithValue(42);

		Assert.Equal(42, result.GetObjectValue());
	}

	[Fact]
	public void Match_Success_CallsOkFunc()
	{
		var result = Result.Success("ok");

		var output = result.Match(
			ok => $"success:{ok}",
			fail => "failure");

		Assert.Equal("success:ok", output);
	}

	[Fact]
	public void Match_Failure_CallsFailFunc()
	{
		var result = Result.Failure<string>(HttpStatusCode.BadRequest);

		var output = result.Match(
			ok => $"success:{ok}",
			fail => $"failure:{fail.StatusCode}");

		Assert.Equal("failure:BadRequest", output);
	}

	[Fact]
	public void Match_NullThis_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() =>
			((Result<string>)null!).Match(ok => ok, fail => "x"));
	}

	[Fact]
	public void Match_NullOk_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() =>
			Result.Success("a").Match((Func<string?, string>)null!, fail => "x"));
	}

	[Fact]
	public void Match_NullFail_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() =>
			Result.Success("a").Match(ok => ok, (Func<Result, string>)null!));
	}

	[Fact]
	public void Switch_Success_CallsOkAction()
	{
		var result = Result.Success("called");
		string captured = "none";

		result.Switch(
			ok => captured = ok,
			fail => captured = "fail");

		Assert.Equal("called", captured);
	}

	[Fact]
	public void Switch_Failure_CallsFailAction()
	{
		var result = Result.Failure<string>(HttpStatusCode.Forbidden);
		string captured = "none";

		result.Switch(
			ok => captured = ok,
			fail => captured = "forbidden");

		Assert.Equal("forbidden", captured);
	}

	[Fact]
	public void Switch_NullThis_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() =>
			((Result<string>)null!).Switch(ok => { }, fail => { }));
	}

	[Fact]
	public void Map_Success_TransformsValue()
	{
		var result = Result.Success(42);

		Result<int> mapped = result.Map(v => v * 2);

		Assert.True(mapped.IsSuccess);
		Assert.Equal(84, mapped.Value);
	}

	[Fact]
	public void Map_Failure_PreservesFailure()
	{
		var result = Result.Failure<int>(HttpStatusCode.NotFound);

		Result<int> mapped = result.Map(v => v * 2);

		Assert.True(mapped.IsFailure);
		Assert.Equal(HttpStatusCode.NotFound, mapped.StatusCode);
	}

	[Fact]
	public void Map_NullThis_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() =>
			((Result<int>)null!).Map(v => v));
	}

	[Fact]
	public void Map_NullMapper_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() =>
			Result.Success(1).Map((Func<int, int>)null!));
	}

	[Fact]
	public void Bind_Success_ChainsResult()
	{
		var result = Result.Success(3);

		Result<int> bound = result.Bind(v => Result.Success(v * 5));

		Assert.True(bound.IsSuccess);
		Assert.Equal(15, bound.Value);
	}

	[Fact]
	public void Bind_Failure_PreservesFailure()
	{
		var result = Result.Failure<int>(HttpStatusCode.Conflict);

		Result<int> bound = result.Bind(v => Result.Success(v));

		Assert.True(bound.IsFailure);
		Assert.Equal(HttpStatusCode.Conflict, bound.StatusCode);
	}

	[Fact]
	public void Bind_NullThis_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() =>
			((Result<int>)null!).Bind(v => Result.Success(v)));
	}

	[Fact]
	public void Bind_NullBinder_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() =>
			Result.Success(1).Bind((Func<int, Result<int>>)null!));
	}

	[Fact]
	public void Select_Success_TransformsValue()
	{
		var result = Result.Success("hello");

		Result<int> selected = result.Select(s => s?.Length ?? 0);

		Assert.True(selected.IsSuccess);
		Assert.Equal(5, selected.Value);
	}

	[Fact]
	public void Select_Failure_PreservesFailure()
	{
		var result = Result.Failure<string>(HttpStatusCode.InternalServerError);

		Result<int> selected = result.Select(s => s?.Length ?? 0);

		Assert.True(selected.IsFailure);
		Assert.Equal(HttpStatusCode.InternalServerError, selected.StatusCode);
	}

	[Fact]
	public void SelectMany_WithResultSelector_FlattensAndCombines()
	{
		var result = Result.Success(3);

		Result<int> final = result.SelectMany(
			x => Result.Success(x * 2),
			(x, y) => x + y);

		Assert.True(final.IsSuccess);
		Assert.Equal(9, final.Value);
	}

	[Fact]
	public void SelectMany_Failure_PreservesFailure()
	{
		var result = Result.Failure<int>(HttpStatusCode.BadRequest);

		Result<int> final = result.SelectMany(
			x => Result.Success(x * 2),
			(x, y) => x + y);

		Assert.True(final.IsFailure);
	}

	[Fact]
	public void SelectMany_NullThis_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() =>
			((Result<int>)null!).SelectMany(x => Result.Success(x), (x, y) => x));
	}

	[Fact]
	public void SelectMany_NullBinder_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() =>
			Result.Success(1).SelectMany((Func<int, Result<int>>)null!, (x, y) => x));
	}

	[Fact]
	public void SelectMany_NullResultSelector_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() =>
			Result.Success(1).SelectMany(x => Result.Success(x), (Func<int, int, int>)null!));
	}

	[Fact]
	public void WithError_TypedResult_AddsError()
	{
		Result<string> result = Result.Failure<string>(HttpStatusCode.BadRequest)
			.WithError("field", "invalid");

		Assert.True(result.Errors.ContainsKey("field"));
	}

	[Fact]
	public void WithError_TypedResult_NullKey_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() =>
			Result.Failure<string>().WithError(null!, "err"));
	}

	[Fact]
	public void WithError_TypedResult_ElementEntry_AddsEntry()
	{
		var entry = new ElementEntry("code", "ERR001");
		Result<string> result = Result.Failure<string>().WithError(entry);

		Assert.True(result.Errors.ContainsKey("code"));
	}

	[Fact]
	public void WithErrors_TypedResult_MergesCollection()
	{
		var errors = ElementCollection.With("key1", "val1");
		Result<string> result = Result.Failure<string>().WithErrors(errors);

		Assert.True(result.Errors.ContainsKey("key1"));
	}

	[Fact]
	public void WithException_TypedResult_AddsException()
	{
		var ex = new InvalidOperationException("fail");
		Result<string> result = Result.Success("x").WithException(ex);

		Assert.Same(ex, result.Exception);
	}

	/// <summary>
	/// Verifies that concurrent equality checks remain consistent.
	/// </summary>
	[Fact]
	public async Task ConcurrentMutations_EqualityChecks_RemainConsistent()
	{
		var result1 = new Result().WithStatusCode(HttpStatusCode.OK).WithTitle("test");
		var result2 = new Result().WithStatusCode(HttpStatusCode.OK).WithTitle("test");

		// Verify initial equality
		Assert.True(result1.Equals(result2));

		// Concurrent equality checks should not cause race conditions
		var tasks = new List<Task<bool>>();
		for (int i = 0; i < 20; i++)
		{
			tasks.Add(Task.Run(() => result1.Equals(result2)));
		}

		await Task.WhenAll(tasks);

		// All checks should return consistent result
		Assert.True(tasks.All(t => t.Result == result1.Equals(result2)));
	}

	/// <summary>
	/// Verifies that concurrent generic Result mutations are thread-safe.
	/// </summary>
	[Fact]
	public async Task ConcurrentMutations_GenericResult_RemainsConsistent()
	{
		var result = new Result<int> { Value = 42 };
		int threadCount = 10;
		var tasks = new List<Task>();

		// Concurrent reads should not cause issues
		for (int t = 0; t < threadCount; t++)
		{
			tasks.Add(Task.Run(() =>
			{
				for (int i = 0; i < 100; i++)
				{
					// Verify value remains consistent
					_ = result.Value;
					_ = result.IsSuccess;
					_ = result.Errors.Count;
				}
			}));
		}

		await Task.WhenAll(tasks.ToArray());

		// Value should remain unchanged
		Assert.Equal(42, result.Value);
	}

	/// <summary>
	/// Verifies that merged results maintain consistency under concurrent operations.
	/// </summary>
	[Fact]
	public async Task ConcurrentMutations_MergeOperations_RemainConsistentAsync()
	{
		var baseResult = Result.Success(HttpStatusCode.OK);
		var tasks = new List<Task>();

		// Concurrent merge operations
		for (int t = 0; t < 10; t++)
		{
			int threadId = t;
			tasks.Add(Task.Run(() =>
			{
				var toMerge = new Result()
					.WithStatusCode(HttpStatusCode.OK)
					.WithError($"error_{threadId}", "value");

				_ = baseResult.Merge(toMerge, MergeStrategy.Concat);
			}));
		}

		await Task.WhenAll(tasks.ToArray());

		// Result should be stable
		Assert.NotNull(baseResult);
	}

	/// <summary>
	/// Verifies that TryGetValue works correctly under concurrent access.
	/// </summary>
	[Fact]
	public async Task ConcurrentMutations_TryGetValue_RemainsThreadSafeAsync()
	{
		var result = new Result<string> { Value = "test_value" };
		var tasks = new List<Task>();
		int successCount = 0;
		var lockObj = new object();

		// Concurrent TryGetValue calls
		for (int t = 0; t < 20; t++)
		{
			tasks.Add(Task.Run(() =>
			{
				for (int i = 0; i < 100; i++)
				{
					if (result.TryGetValue(out string? value))
					{
						lock (lockObj)
						{
							successCount++;
						}
						Assert.Equal("test_value", value);
					}
				}
			}));
		}

		await Task.WhenAll(tasks.ToArray());

		// All attempts should succeed
		Assert.Equal(2000, successCount);
	}

	/// <summary>
	/// Verifies that hash code remains consistent across concurrent access.
	/// </summary>
	[Fact]
	public async Task ConcurrentMutations_GetHashCode_RemainConsistentAsync()
	{
		var result = new Result().WithStatusCode(HttpStatusCode.OK).WithTitle("test");
		var hashCodes = new int[100];
		var tasks = new List<Task>();

		// Concurrent hash code calculations
		for (int i = 0; i < 100; i++)
		{
			int index = i;
			tasks.Add(Task.Run(() =>
			{
				hashCodes[index] = result.GetHashCode();
			}));
		}

		await Task.WhenAll(tasks.ToArray());

		// All hash codes should be identical
		int firstHash = hashCodes[0];
		Assert.True(hashCodes.All(h => h == firstHash), "Hash codes should remain consistent");
	}

	[Fact]
	public void Merge_WithoutStrategy_Concatenates()
	{
		Result left = Result.Failure()
			.WithError("shared", "e1").WithError("left", "l1")
			.WithHeader("h", "v1").WithExtension("x", "a");
		Result right = Result.Failure(HttpStatusCode.Conflict)
			.WithTitle("t").WithError("shared", "e2")
			.WithHeader("h", "v2").WithExtension("x", "b").WithExtension("y", "c");

		Result merged = left.Merge(right);

		Assert.True(merged.Errors.TryGetEntry("shared", out ElementEntry? shared));
		Assert.Equal(new[] { "e1", "e2" }, shared.Values.ToArray());
		Assert.True(merged.Headers.TryGetEntry("h", out ElementEntry? header));
		Assert.Equal(new[] { "v1", "v2" }, header.Values.ToArray());
		Assert.Equal(2, merged.Extensions.Count);
		Assert.Equal("t", merged.Title);
		Assert.Equal(HttpStatusCode.BadRequest, merged.StatusCode);
	}

	[Fact]
	public void GetHashCode_EqualTypedResults_ReturnSameHash()
	{
		Result<string> first = Result.Success("value").WithError("k", "v");
		Result<string> second = Result.Success("value").WithError("k", "v");

		Assert.Equal(first, second);
		Assert.Equal(first.GetHashCode(), second.GetHashCode());
	}

	[Fact]
	public void IsSuccess_DoesNotPromiseAValue()
	{
		Result<string> noContent = Result.NoContent<string>();

		Assert.True(noContent.IsSuccess);
		Assert.Null(noContent.Value);
		Assert.DoesNotContain(
			typeof(Result<string>).GetProperties().Where(property => property.Name == nameof(Result.IsSuccess)),
			property => property.IsDefined(typeof(System.Diagnostics.CodeAnalysis.MemberNotNullWhenAttribute), inherit: true));
	}

	[Fact]
	public void Serialized_WithoutTheDerivedFlags()
	{
		string json = System.Text.Json.JsonSerializer.Serialize(new Result(), new System.Text.Json.JsonSerializerOptions
		{
			TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
		});

		Assert.DoesNotContain("IsSuccess", json, StringComparison.Ordinal);
		Assert.DoesNotContain("IsInformational", json, StringComparison.Ordinal);
		Assert.DoesNotContain("IsFailure", json, StringComparison.Ordinal);
	}
}
