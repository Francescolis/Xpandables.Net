using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Results;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCore.Benchmarks;

/// <summary>
/// The library's steps of a request, each alone, against what ASP.NET Core does for the same step where it has one: the
/// header writer of a success, its resolution, the problem details of a failure and of an invalid body, the result of an
/// exception, the endpoint validator on a valid argument, and MVC's model state as a result.
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class AnatomyBenchmarks
{
	private static readonly User Jane = Users.Get(42);
	private static readonly Exception Boom = new InvalidOperationException("boom");
	private static readonly CreateUser Valid = new() { Name = "Jane", Email = "jane@example.com" };

	private ServiceProvider _services = null!;
	private IServiceScope _scope = null!;
	private DefaultHttpContext _context = null!;
	private ResultHeaderWriter _headerWriter = null!;
	private ResultEndpointValidator _validator = null!;
	private ModelStateDictionary _modelState = null!;
	private Result _notFound = null!;
	private Result _invalid = null!;

	[GlobalSetup]
	public void Setup()
	{
		_services = new ServiceCollection()
			.AddLogging()
			.AddXResultEndpointValidator()
			.AddXAspNetCoreBenchmarksValidators()
			.BuildServiceProvider();
		_scope = _services.CreateScope();
		_context = new DefaultHttpContext { RequestServices = _scope.ServiceProvider };
		_context.Request.Path = "/users";
		_context.SetEndpoint(new Endpoint(static _ => Task.CompletedTask, new EndpointMetadataCollection(), "users"));
		_headerWriter = new ResultHeaderWriter();
		_validator = (ResultEndpointValidator)_scope.ServiceProvider.GetRequiredService<IResultEndpointValidator>();
		_modelState = new ModelStateDictionary();
		_modelState.AddModelError("Name", "The Name field is required.");
		_modelState.AddModelError("Email", "The Email field is not a valid e-mail address.");
		_notFound = Result.Failure(HttpStatusCode.NotFound).WithTitle("User not found");
		_invalid = Result.Failure().WithError("Name", "The Name field is required.").WithError("Email", "The Email field is not a valid e-mail address.");
	}

	[GlobalCleanup]
	public void Cleanup()
	{
		_scope.Dispose();
		_services.Dispose();
	}

	// ---- A success's headers -------------------------------------------------------------------

	[BenchmarkCategory("SuccessHeaders"), Benchmark(Baseline = true)]
	public int StatusByHand()
	{
		_context.Response.StatusCode = StatusCodes.Status200OK;
		return _context.Response.StatusCode;
	}

	[BenchmarkCategory("SuccessHeaders"), Benchmark]
	public async Task<int> HeaderWriterAsync()
	{
		await _headerWriter.WriteAsync(_context, Result.Success(Jane)).ConfigureAwait(false);
		return _context.Response.StatusCode;
	}

	[BenchmarkCategory("Resolution"), Benchmark]
	public object? HeaderWriterResolved() => _context.RequestServices.GetService<IResultHeaderWriter>();

	// ---- Failures -----------------------------------------------------------------------------

	[BenchmarkCategory("NotFound"), Benchmark(Baseline = true)]
	public Microsoft.AspNetCore.Mvc.ProblemDetails NotFoundByHand() => new()
	{
		Title = "User not found",
		Status = StatusCodes.Status404NotFound,
		Type = "https://tools.ietf.org/html/rfc9110#section-15.5.5",
	};

	[BenchmarkCategory("NotFound"), Benchmark]
	public Microsoft.AspNetCore.Mvc.ProblemDetails NotFoundProblemDetails() => _notFound.ToProblemDetails(_context);

	[BenchmarkCategory("Invalid"), Benchmark(Baseline = true)]
	public Microsoft.AspNetCore.Mvc.ProblemDetails InvalidByHand() => new HttpValidationProblemDetails(new Dictionary<string, string[]>
	{
		["Name"] = ["The Name field is required."],
		["Email"] = ["The Email field is not a valid e-mail address."],
	});

	[BenchmarkCategory("Invalid"), Benchmark]
	public Microsoft.AspNetCore.Mvc.ProblemDetails InvalidProblemDetails() => _invalid.ToProblemDetails(_context);

	[BenchmarkCategory("Invalid"), Benchmark]
	public Result ModelStateToResult() => _modelState.ToResult();

	[BenchmarkCategory("Exception"), Benchmark]
	public Result ExceptionToResult() => Boom.ToResult();

	// ---- Validation of a valid argument --------------------------------------------------------

	[BenchmarkCategory("Validation"), Benchmark(Baseline = true)]
	public async Task<int> ValidatorAloneAsync()
	{
		IValidator validator = _scope.ServiceProvider.GetRequiredService<IValidatorProvider>().GetRequiredValidator(typeof(CreateUser));
		return (await validator.ValidateAsync(Valid).ConfigureAwait(false)).Count;
	}

	[BenchmarkCategory("Validation"), Benchmark]
	public async Task<object?> EndpointValidatorAsync() =>
		await _validator.ValidateAsync(
			new DefaultEndpointFilterInvocationContext(_context, Valid),
			static _ => ValueTask.FromResult<object?>(null)).ConfigureAwait(false);
}
