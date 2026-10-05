using System.Net;
using System.Results;
using System.Text.Json;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace System.Net.Benchmarks;

/// <summary>
/// <see cref="Result"/> against the minimal native outcome: creating a success and a failure with errors, mapping a
/// success and a failure, an exception as a failure, problem details read from JSON, and the JSON of a success and of a
/// failure. Comparing, hashing and merging results are measured alone.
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
		Console.WriteLine($"// success JSON, native:  {JsonSerializer.Serialize(_nativeSuccess, BenchJsonContext.Default.NativeResultUser)}");
		Console.WriteLine($"// success JSON, library: {JsonSerializer.Serialize(Result.Success(Data.Jane), BenchJsonContext.Default.ResultUser)}");
		Console.WriteLine($"// failure JSON, native:  {JsonSerializer.Serialize(_nativeFailure, BenchJsonContext.Default.NativeProblem)}");
		Console.WriteLine($"// failure JSON, library: {JsonSerializer.Serialize(LibraryFailure(), BenchJsonContext.Default.Result)}");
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
	public Result<string> LibraryMapSuccess() => _success.Map(static user => user.Name);

	[BenchmarkCategory("MapFailure"), Benchmark(Baseline = true)]
	public NativeResult<string> NativeMapFailure() => new(default, (HttpStatusCode)_nativeFailure.Status);

	[BenchmarkCategory("MapFailure"), Benchmark]
	public Result<string> LibraryMapFailure() => _failure.Map(static user => user.Name);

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

	[BenchmarkCategory("JsonSuccess"), Benchmark(Baseline = true)]
	public string NativeSuccessJson() => JsonSerializer.Serialize(_nativeSuccess, BenchJsonContext.Default.NativeResultUser);

	[BenchmarkCategory("JsonSuccess"), Benchmark]
	public string LibrarySuccessJson() => JsonSerializer.Serialize(Result.Success(Data.Jane), BenchJsonContext.Default.ResultUser);

	[BenchmarkCategory("JsonFailure"), Benchmark(Baseline = true)]
	public string NativeFailureJson() => JsonSerializer.Serialize(_nativeFailure, BenchJsonContext.Default.NativeProblem);

	[BenchmarkCategory("JsonFailure"), Benchmark]
	public string LibraryFailureJson() => JsonSerializer.Serialize(_failure, BenchJsonContext.Default.ResultUser);

	// ---- Comparing, hashing, merging (alone) --------------------------------------------------

	[BenchmarkCategory("Compare"), Benchmark]
	public bool LibraryEquals() => _failure.Equals(_otherFailure);

	[BenchmarkCategory("Compare"), Benchmark]
	public int LibraryHash() => _failure.GetHashCode();

	[BenchmarkCategory("Compare"), Benchmark]
	public Result LibraryMerge() => _failure.Merge(_otherFailure);
}
