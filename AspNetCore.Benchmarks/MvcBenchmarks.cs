using System.Net;
using System.Results;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCore.Benchmarks;

/// <summary>
/// Controller actions answering with a <see cref="Result"/> (AspNetCore.Mvc), against the same actions written with MVC
/// alone: a value, a creation with its location, an invalid body (<c>[ApiController]</c>'s answer), a failure as problem
/// details. Each side is its own application with its own controller on the same routes. The setup sends each request
/// once to both and checks the answers.
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class MvcBenchmarks
{
	private WebPipeline _native = null!;
	private WebPipeline _library = null!;

	private static WebPipeline App<TController>(bool library) => WebPipeline.Create(
		services =>
		{
			// The controllers' assembly, explicitly: the benchmark process's entry assembly is BenchmarkDotNet's.
			_ = services.AddControllers()
				.AddApplicationPart(typeof(MvcBenchmarks).Assembly)
				.AddJsonOptions(static options => options.JsonSerializerOptions.TypeInfoResolverChain.Insert(0, BenchJsonContext.Default))
				.ConfigureApplicationPartManager(static parts => parts.FeatureProviders.Add(new OnlyController(typeof(TController))));
			if (library)
			{
				_ = services.AddXControllerResultMvcOptions();
			}
		},
		static app => app.MapControllers());

	[GlobalSetup]
	public async Task SetupAsync()
	{
		_native = App<NativeUsersController>(library: false);
		_library = App<LibraryUsersController>(library: true);

		(string Name, Func<WebPipeline, Task<string>> Send, bool SameBody)[] requests =
		[
			("GET a value", static pipeline => pipeline.DescribeAsync("GET", "/users/42"), true),
			("POST a valid body, 201 with its location", static pipeline => pipeline.DescribeAsync("POST", "/users", Users.ValidBody), true),
			("POST an invalid body, 400", static pipeline => pipeline.DescribeAsync("POST", "/users", Users.InvalidBody), false),
			("a failure, 404", static pipeline => pipeline.DescribeAsync("GET", "/missing"), false),
		];

		foreach ((string name, Func<WebPipeline, Task<string>> send, bool sameBody) in requests)
		{
			string native = await send(_native).ConfigureAwait(false);
			string library = await send(_library).ConfigureAwait(false);
			Console.WriteLine($"// {name}\n//   native:  {native}\n//   library: {library}");
			Comparison.Check(name, native, library, sameBody);
		}
	}

	[GlobalCleanup]
	public async Task CleanupAsync()
	{
		await _native.DisposeAsync().ConfigureAwait(false);
		await _library.DisposeAsync().ConfigureAwait(false);
	}

	[BenchmarkCategory("GetValue"), Benchmark(Baseline = true)]
	public Task<int> NativeGetAsync() => _native.SendAsync("GET", "/users/42");

	[BenchmarkCategory("GetValue"), Benchmark]
	public Task<int> LibraryGetAsync() => _library.SendAsync("GET", "/users/42");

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

	/// <summary>Keeps one controller: each application serves the same routes with its own.</summary>
	private sealed class OnlyController(Type controller) : IApplicationFeatureProvider<ControllerFeature>
	{
		public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
		{
			foreach (System.Reflection.TypeInfo type in feature.Controllers.Where(type => type.AsType() != controller).ToArray())
			{
				_ = feature.Controllers.Remove(type);
			}
		}
	}
}

[ApiController]
public sealed class NativeUsersController : ControllerBase
{
	[HttpGet("users/{id:int}")]
	public ActionResult<User> Get(int id) => Users.Get(id);

	[HttpGet("missing")]
	public IActionResult Missing() => Problem(title: "User not found", statusCode: StatusCodes.Status404NotFound);

	[HttpPost("users")]
	public ActionResult<User> Post(CreateUser user) => Created("/users/7", Users.Get(7));
}

[ApiController]
public sealed class LibraryUsersController : ControllerBase
{
	[HttpGet("users/{id:int}")]
	public Result<User> Get(int id) => Result.Success(Users.Get(id));

	[HttpGet("missing")]
	public Result Missing() => Result.Failure(HttpStatusCode.NotFound).WithTitle("User not found");

	[HttpPost("users")]
	public Result Post(CreateUser user) =>
		Result.Success(Users.Get(7), HttpStatusCode.Created).WithLocation(new Uri("/users/7", UriKind.Relative));
}
