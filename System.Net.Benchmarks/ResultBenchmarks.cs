using System.Net;
using System.Results;
using System.Text.Json;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace System.Net.Benchmarks;

/// <summary>
/// <see cref="Result"/> against the minimal native outcome: creating a success and a failure with errors, mapping a
/// success and a failure, an exception as a failure, and problem details read from JSON (a result is not
/// serialized). Comparing, hashing and merging results are measured alone.
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class ResultBenchmarks
{
	private static readonly Exception Boom = new InvalidOperationException("boom");

	private readonly NativeResult<User> _nativeSuccess = new(Data.Jane, HttpStatusCode.OK);
	private readonly NativeProblem _nativeFailure = NativeFailure();
	private readonly Result<User> _success = Result.Success(Data.Jane);
	private Result<User> _failure = null!;
	private Result<User> _otherFailure = null!;

	[GlobalSetup]
	public void Setup()
	{
		_failure = LibraryFailure().ToResult<User>();
		_otherFailure = LibraryFailure().ToResult<User>();
		Result parsed = Data.ProblemJson.ToResult();
		if (parsed.StatusCode != HttpStatusCode.Conflict || parsed.Errors.Count != 2)
		{
			throw new InvalidOperationException("The problem details were not read.");
		}
	}

	// ---- Creation -----------------------------------------------------------------------------

	[BenchmarkCategory("Success"), Benchmark(Baseline = true)]
	public NativeResult<User> NativeSuccess() => new(Data.Jane, HttpStatusCode.OK);

	[BenchmarkCategory("Success"), Benchmark]
	public Result<User> LibrarySuccess() => Result.Success(Data.Jane);

	[BenchmarkCategory("Failure"), Benchmark(Baseline = true)]
	public NativeProblem NativeFailureWithErrors() => NativeFailure();

	[BenchmarkCategory("Failure"), Benchmark]
	public Result LibraryFailureWithErrors() => LibraryFailure();

	private static NativeProblem NativeFailure() => new()
	{
		Title = "Conflict",
		Status = 409,
		Errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
		{
			["name"] = ["taken"],
			["email"] = ["invalid"],
		},
	};

	private static Result LibraryFailure() =>
		Result.Failure(HttpStatusCode.Conflict).WithTitle("Conflict").WithError("name", "taken").WithError("email", "invalid");

	// ---- Mapping ------------------------------------------------------------------------------

	[BenchmarkCategory("MapSuccess"), Benchmark(Baseline = true)]
	public NativeResult<string> NativeMapSuccess() =>
		_nativeSuccess.Status == HttpStatusCode.OK ? new(_nativeSuccess.Value!.Name, _nativeSuccess.Status) : new(default, _nativeSuccess.Status);

	[BenchmarkCategory("MapSuccess"), Benchmark]
	public Result<string> LibraryMapSuccess() => _success.Map(static user => user!.Name);

	[BenchmarkCategory("MapFailure"), Benchmark(Baseline = true)]
	public NativeResult<string> NativeMapFailure() => new(default, (HttpStatusCode)_nativeFailure.Status);

	[BenchmarkCategory("MapFailure"), Benchmark]
	public Result<string> LibraryMapFailure() => _failure.Map(static user => user!.Name);

	// ---- From exceptions and JSON -------------------------------------------------------------

	[BenchmarkCategory("Exception"), Benchmark(Baseline = true)]
	public NativeProblem NativeFromException() => new()
	{
		Title = "Internal Server Error",
		Status = Boom is ArgumentException ? 400 : 500,
		Detail = "An unexpected error occurred. Contact the administrator if it persists.",
	};

	[BenchmarkCategory("Exception"), Benchmark]
	public Result LibraryFromException() => Boom.ToResult();

	[BenchmarkCategory("ParseProblem"), Benchmark(Baseline = true)]
	public NativeProblem? NativeParseProblem() => JsonSerializer.Deserialize(Data.ProblemJson, BenchJsonContext.Default.NativeProblem);

	[BenchmarkCategory("ParseProblem"), Benchmark]
	public Result LibraryParseProblem() => Data.ProblemJson.ToResult();

	// ---- Comparing, hashing, merging (alone) --------------------------------------------------

	[BenchmarkCategory("Compare"), Benchmark]
	public bool LibraryEquals() => _failure.Equals(_otherFailure);

	[BenchmarkCategory("Compare"), Benchmark]
	public int LibraryHash() => _failure.GetHashCode();

	[BenchmarkCategory("Compare"), Benchmark]
	public Result LibraryMerge() => _failure.Merge(_otherFailure);
}
