using System.Net;
using System.Results;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCore.Benchmarks;

/// <summary>
/// Minimal API endpoints answering with a <see cref="Result"/> (AspNetCore.Net), against the same endpoints written with
/// ASP.NET Core alone: a value, a creation with its location after validating the body, an invalid body, a failure as
/// problem details, an unhandled exception, and the event-context middleware. Each side is its own application, the
/// library's replacing services the native one keeps (problem details). The setup sends each request once to both and
/// checks the answers.
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class MinimalApiBenchmarks
{
	private WebPipeline _native = null!;
	private WebPipeline _library = null!;
	private WebPipeline _libraryWithEventContext = null!;

	internal static WebPipeline Native() => WebPipeline.Create(
		static services =>
		{
			_ = services.ConfigureHttpJsonOptions(static options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, BenchJsonContext.Default));
			_ = services.AddProblemDetails();
			_ = services.AddValidation();
		},
		static app =>
		{
			_ = app.UseExceptionHandler();
			_ = app.MapGet("/users/{id:int}", static (int id) => TypedResults.Ok(Users.Get(id)));
			_ = app.MapGet("/missing", static () => TypedResults.Problem(title: "User not found", statusCode: StatusCodes.Status404NotFound));
			_ = app.MapPost("/users", static (CreateUser user) => TypedResults.Created("/users/7", Users.Get(7)));
			_ = app.MapGet("/boom", static User () => throw new InvalidOperationException("boom"));
		});

	internal static WebPipeline Library(bool eventContext = false) => WebPipeline.Create(
		services =>
		{
			_ = services
				.AddXJsonSerializerOptions(static options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, BenchJsonContext.Default))
				.AddXResultMiddleware()
				.AddXResultProblemDetails()
				.AddXResultEndpointValidator()
				.AddXAspNetCoreBenchmarksValidators();
			if (eventContext)
			{
				_ = services.AddXEventContextAccessor().AddXEventContextMiddleware();
			}
		},
		app =>
		{
			_ = app.UseXResultMiddleware();
			if (eventContext)
			{
				_ = app.UseXEventContextMiddleware();
			}

			_ = app.MapGet("/users/{id:int}", static (int id) => Result.Success(Users.Get(id))).WithXResultSupport();
			_ = app.MapGet("/missing", static () => Result.Failure(HttpStatusCode.NotFound).WithTitle("User not found")).WithXResultSupport();
			_ = app.MapPost("/users", static (CreateUser user) =>
					Result.Success(Users.Get(7), HttpStatusCode.Created).WithLocation(new Uri("/users/7", UriKind.Relative)))
				.WithXValidationSupport()
				.WithXResultSupport();
			_ = app.MapGet("/boom", static Result () => throw new InvalidOperationException("boom")).WithXResultSupport();
		});

	[GlobalSetup]
	public async Task SetupAsync()
	{
		_native = Native();
		_library = Library();
		_libraryWithEventContext = Library(eventContext: true);

		(string Name, Func<WebPipeline, Task<string>> Send, bool SameBody)[] requests =
		[
			("GET a value", static pipeline => pipeline.DescribeAsync("GET", "/users/42"), true),
			("POST a valid body, 201 with its location", static pipeline => pipeline.DescribeAsync("POST", "/users", Users.ValidBody), true),
			("POST an invalid body, 400", static pipeline => pipeline.DescribeAsync("POST", "/users", Users.InvalidBody), false),
			("a failure, 404", static pipeline => pipeline.DescribeAsync("GET", "/missing"), false),
			("an exception, 500", static pipeline => pipeline.DescribeAsync("GET", "/boom"), false),
		];

		foreach ((string name, Func<WebPipeline, Task<string>> send, bool sameBody) in requests)
		{
			string native = await send(_native).ConfigureAwait(false);
			string library = await send(_library).ConfigureAwait(false);
			Console.WriteLine($"// {name}\n//   native:  {native}\n//   library: {library}");
			Comparison.Check(name, native, library, sameBody);
		}

		Comparison.Check("GET with the event context", await _library.DescribeAsync("GET", "/users/42").ConfigureAwait(false),
			await _libraryWithEventContext.DescribeAsync("GET", "/users/42").ConfigureAwait(false), sameBody: true);
	}

	[GlobalCleanup]
	public async Task CleanupAsync()
	{
		await _native.DisposeAsync().ConfigureAwait(false);
		await _library.DisposeAsync().ConfigureAwait(false);
		await _libraryWithEventContext.DisposeAsync().ConfigureAwait(false);
	}

	[BenchmarkCategory("GetValue"), Benchmark(Baseline = true)]
	public Task<int> NativeGetAsync() => _native.SendAsync("GET", "/users/42");

	[BenchmarkCategory("GetValue"), Benchmark]
	public Task<int> LibraryGetAsync() => _library.SendAsync("GET", "/users/42");

	[BenchmarkCategory("GetValue"), Benchmark]
	public Task<int> LibraryGetWithEventContextAsync() => _libraryWithEventContext.SendAsync("GET", "/users/42");

	[BenchmarkCategory("PostCreated"), Benchmark(Baseline = true)]
	public Task<int> NativePostAsync() => _native.SendAsync("POST", "/users", Users.ValidBody);

	[BenchmarkCategory("PostCreated"), Benchmark]
	public Task<int> LibraryPostAsync() => _library.SendAsync("POST", "/users", Users.ValidBody);

	[BenchmarkCategory("PostInvalid"), Benchmark(Baseline = true)]
	public Task<int> NativeInvalidAsync() => _native.SendAsync("POST", "/users", Users.InvalidBody);

	[BenchmarkCategory("PostInvalid"), Benchmark]
	public Task<int> LibraryInvalidAsync() => _library.SendAsync("POST", "/users", Users.InvalidBody);

	[BenchmarkCategory("NotFound"), Benchmark(Baseline = true)]
	public Task<int> NativeNotFoundAsync() => _native.SendAsync("GET", "/missing");

	[BenchmarkCategory("NotFound"), Benchmark]
	public Task<int> LibraryNotFoundAsync() => _library.SendAsync("GET", "/missing");

	[BenchmarkCategory("Exception"), Benchmark(Baseline = true)]
	public Task<int> NativeExceptionAsync() => _native.SendAsync("GET", "/boom");

	[BenchmarkCategory("Exception"), Benchmark]
	public Task<int> LibraryExceptionAsync() => _library.SendAsync("GET", "/boom");
}
