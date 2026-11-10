using System.Net;
using System.Results;
using System.Text.Json;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AspNetCore.Mvc.Tests;

/// <summary>Xpandables.AspNetCore.Mvc: controller result integration (moved from AspNetCore.Net in A1).</summary>
public sealed class ControllerResultTests
{
	[Fact]
	public void ControllerResultMvcOptions_LeavesEndpointRoutingOn()
	{
		MvcOptions options = new();

		new ControllerResultMvcOptions().Configure(options);

		Assert.True(options.EnableEndpointRouting);
	}


	[Fact]
	public async Task ControllerResultFilter_Failure_IsAProblemDetails()
	{
		HttpContext context = CreateContext();
		ResultExecutingContext executing = CreateResultContext(context, Result.Failure(HttpStatusCode.NotFound).WithDetail("No order 42."));

		await new ControllerResultFilter().OnResultExecutionAsync(executing, () => Task.FromResult<ResultExecutedContext>(null!));

		ObjectResult objectResult = Assert.IsAssignableFrom<ObjectResult>(executing.Result);
		ProblemDetails problem = Assert.IsAssignableFrom<ProblemDetails>(objectResult.Value);
		Assert.Equal(StatusCodes.Status404NotFound, objectResult.StatusCode);
		Assert.Equal(StatusCodes.Status404NotFound, problem.Status);
	}


	[Fact]
	public async Task ControllerResultFilter_Failure_IsLoggedAsOnTheMinimalApiPath()
	{
		RecordingLoggerFactory loggers = new();
		HttpContext context = CreateContext(services => services.AddSingleton<ILoggerFactory>(loggers));
		context.Request.Method = "GET";
		context.Request.Path = "/orders/42";
		ResultExecutingContext executing = CreateResultContext(context, Result.Failure(HttpStatusCode.NotFound).WithDetail("No order 42."));

		await new ControllerResultFilter().OnResultExecutionAsync(executing, () => Task.FromResult<ResultExecutedContext>(null!));

		(string category, LogLevel level, EventId eventId, string message) = Assert.Single(loggers.Entries);
		Assert.Equal("ResultMiddleware", category);
		Assert.Equal(LogLevel.Information, level);
		Assert.Equal(1, eventId.Id);
		Assert.StartsWith("Request GET /orders/42 produced a client failure: NotFound", message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task ControllerResultFilter_FailureWithoutErrors_IsPlainProblemDetails_WithErrors_MvcValidation()
	{
		HttpContext context = CreateContext();
		ResultExecutingContext notFound = CreateResultContext(context, Result.Failure(HttpStatusCode.NotFound));
		ResultExecutingContext conflict = CreateResultContext(context,
			Result.Failure(HttpStatusCode.Conflict).WithError("name", "taken").WithExtension("code", "N1"));

		await new ControllerResultFilter().OnResultExecutionAsync(notFound, () => Task.FromResult<ResultExecutedContext>(null!));
		await new ControllerResultFilter().OnResultExecutionAsync(conflict, () => Task.FromResult<ResultExecutedContext>(null!));

		Assert.IsType<ProblemDetails>(Assert.IsAssignableFrom<ObjectResult>(notFound.Result).Value);
		ValidationProblemDetails validation = Assert.IsType<ValidationProblemDetails>(Assert.IsAssignableFrom<ObjectResult>(conflict.Result).Value);
		Assert.Equal(["taken"], validation.Errors["name"]);
		Assert.Equal("N1", validation.Extensions["code"]);
		Assert.True(validation.Extensions.ContainsKey("traceId"));
		Assert.Equal(409, validation.Status);
	}

	[Fact]
	public async Task ControllerResultFilter_SuccessWithoutValue_SendsNoEnvelope()
	{
		HttpContext context = CreateContext();
		ResultExecutingContext executing = CreateResultContext(context, Result.Success(HttpStatusCode.NoContent));

		await new ControllerResultFilter().OnResultExecutionAsync(executing, () => Task.FromResult<ResultExecutedContext>(null!));

		Assert.IsNotType<ObjectResult>(executing.Result, exactMatch: false);
		Assert.Equal(StatusCodes.Status204NoContent, Assert.IsAssignableFrom<Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult>(executing.Result).StatusCode);
	}


	[Fact] // A1 Review Focus 5: a JIT application using both packages
	public void AddXControllerResultMvcOptions_RegistersTheFilters_EndpointRoutingStaysOn()
	{
		var services = new ServiceCollection();
		services.AddControllers();
		services.AddXControllerResultMvcOptions();
		using ServiceProvider provider = services.BuildServiceProvider();

		MvcOptions options = provider.GetRequiredService<IOptions<MvcOptions>>().Value;

		Assert.True(options.EnableEndpointRouting);
		Assert.Contains(options.Filters, filter => filter is TypeFilterAttribute { ImplementationType.Name: "ControllerResultFilter" });
	}

	[Fact]
	public void AddXControllerResultMvcOptions_ThrowsArgumentNullException_WhenServicesIsNull()
	{
		// Called through its class: ASP.NET Core MVC already declares Microsoft.Extensions.DependencyInjection.
		// MvcServiceCollectionExtensions, so a class of that name made such a call ambiguous (CS0433).
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			ControllerResultServiceCollectionExtensions.AddXControllerResultMvcOptions(null!));
		Assert.Equal("services", exception.ParamName);
	}


	[Fact]
	public void AddXControllerResultMvcOptions_RegistersConfigureOptions()
	{
		var services = new ServiceCollection();

		services.AddXControllerResultMvcOptions();
		ServiceProvider provider = services.BuildServiceProvider();

		IConfigureOptions<MvcOptions>? configureOptions = provider.GetService<IConfigureOptions<MvcOptions>>();
		Assert.NotNull(configureOptions);
		Assert.Contains(provider.GetServices<IConfigureOptions<ApiBehaviorOptions>>(), options => options is ControllerResultMvcOptions);
	}


	[Fact] // owner ruling: content negotiation is the application's
	public void ControllerResultMvcOptions_LeavesContentNegotiationAlone()
	{
		MvcOptions options = new();

		new ControllerResultMvcOptions().Configure(options);

		Assert.False(options.RespectBrowserAcceptHeader);
		Assert.False(options.ReturnHttpNotAcceptable);
	}

	[Fact] // review: a second registration added the filters twice; review focus 5
	public void AddXControllerResultMvcOptions_CalledTwice_AddsEachFilterOnce()
	{
		var services = new ServiceCollection();
		services.AddControllers();
		services.AddXControllerResultMvcOptions().AddXControllerResultMvcOptions();
		using ServiceProvider provider = services.BuildServiceProvider();

		MvcOptions options = provider.GetRequiredService<IOptions<MvcOptions>>().Value;

		Assert.Single(options.Filters, filter => filter is TypeFilterAttribute { ImplementationType.Name: "ControllerResultFilter" });
	}

	[Fact] // owner ruling (final review): not every controller — a view controller re-renders its form, an action may own ModelState
	public void AddXControllerResultMvcOptions_DoesNotApplyTheValidationFilterGlobally()
	{
		var services = new ServiceCollection();
		services.AddControllers();
		services.AddXControllerResultMvcOptions();
		using ServiceProvider provider = services.BuildServiceProvider();

		MvcOptions options = provider.GetRequiredService<IOptions<MvcOptions>>().Value;

		Assert.DoesNotContain(options.Filters, filter => filter is TypeFilterAttribute { ImplementationType.Name: "ControllerResultValidationFilterAttribute" });
	}

	[Fact] // final review: MVC's ApiBehaviorOptionsSetup, registered by AddControllers after us, overwrote the factory
	public void AddXControllerResultMvcOptions_BeforeAddControllers_StillUnifiesApiController()
	{
		var services = new ServiceCollection();
		services.AddXControllerResultMvcOptions();
		services.AddControllers();
		using ServiceProvider provider = services.BuildServiceProvider();
		ApiBehaviorOptions behavior = provider.GetRequiredService<IOptions<ApiBehaviorOptions>>().Value;
		ActionContext actionContext = new(CreateContext(), new RouteData(), new ActionDescriptor());
		actionContext.ModelState.AddModelError("Name", "Name is required.");

		ObjectResult response = Assert.IsAssignableFrom<ObjectResult>(behavior.InvalidModelStateResponseFactory(actionContext));

		Assert.IsAssignableFrom<Result>(response.Value);
	}

	[Fact] // owner ruling (final review): MVC renders traceId and CustomizeProblemDetails as the minimal API path does
	public async Task ControllerResultFilter_Failure_HasTraceIdAndTheApplicationsCustomization()
	{
		HttpContext context = CreateContext(services =>
			services.AddProblemDetails(options => options.CustomizeProblemDetails = problem => problem.ProblemDetails.Extensions["tenant"] = "acme"));
		context.TraceIdentifier = "trace-1";
		ResultExecutingContext executing = CreateResultContext(context, Result.Failure(HttpStatusCode.NotFound));

		await new ControllerResultFilter().OnResultExecutionAsync(executing, () => Task.FromResult<ResultExecutedContext>(null!));

		ProblemDetails problem = Assert.IsAssignableFrom<ProblemDetails>(Assert.IsAssignableFrom<ObjectResult>(executing.Result).Value);
		Assert.Equal("trace-1", problem.Extensions["traceId"]);
		Assert.Equal("acme", problem.Extensions["tenant"]);
	}

	[Fact] // owner ruling: [ApiController]'s automatic 400 is the same problem details as every other failure
	public async Task ApiControllerInvalidModel_IsTheResultProblemDetails()
	{
		var services = new ServiceCollection();
		services.AddControllers();
		services.AddXControllerResultMvcOptions();
		using ServiceProvider provider = services.BuildServiceProvider();
		ApiBehaviorOptions behavior = provider.GetRequiredService<IOptions<ApiBehaviorOptions>>().Value;
		HttpContext context = CreateContext();
		ActionContext actionContext = new(context, new RouteData(), new ActionDescriptor());
		actionContext.ModelState.AddModelError("Name", "Name is required.");
		actionContext.ModelState.AddModelError(string.Empty, "Start must precede End.");

		IActionResult response = behavior.InvalidModelStateResponseFactory(actionContext);
		ResultExecutingContext executing = new(actionContext, [], response, controller: new object());
		await new ControllerResultFilter().OnResultExecutionAsync(executing, () => Task.FromResult<ResultExecutedContext>(null!));

		ObjectResult objectResult = Assert.IsAssignableFrom<ObjectResult>(executing.Result);
		// MVC's ValidationProblemDetails: its XML formatters write it, not HttpValidationProblemDetails (owner ruling).
		ValidationProblemDetails problem = Assert.IsType<ValidationProblemDetails>(objectResult.Value);
		Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
		Assert.Equal(["Name is required."], problem.Errors["Name"]);
		Assert.Equal(["Start must precede End."], problem.Errors["$"]);
	}

	[Fact] // review focus 2: the documented way back to MVC's own response
	public void AnApplicationFactory_ConfiguredAfter_Wins()
	{
		Func<ActionContext, IActionResult> mine = static _ => new StatusCodeResult(StatusCodes.Status422UnprocessableEntity);
		var services = new ServiceCollection();
		services.AddControllers();
		services.AddXControllerResultMvcOptions();
		services.Configure<ApiBehaviorOptions>(options => options.InvalidModelStateResponseFactory = mine);
		using ServiceProvider provider = services.BuildServiceProvider();

		Assert.Same(mine, provider.GetRequiredService<IOptions<ApiBehaviorOptions>>().Value.InvalidModelStateResponseFactory);
	}

	private static HttpContext CreateContext(Action<IServiceCollection>? configure = null)
	{
		ServiceCollection services = new();
		services.AddLogging();
		services.AddProblemDetails();
		configure?.Invoke(services);
		services.AddSingleton<IWebHostEnvironment>(new TestEnvironment());

		DefaultHttpContext context = new() { RequestServices = services.BuildServiceProvider() };
		context.Response.Body = new MemoryStream();
		return context;
	}

	private static ResultExecutingContext CreateResultContext(HttpContext context, Result result) =>
		new(
			new ActionContext(context, new RouteData(), new ActionDescriptor()),
			[],
			new ObjectResult(result),
			controller: new object());

	private sealed class RecordingLoggerFactory : ILoggerFactory
	{
		public List<(string Category, LogLevel Level, EventId EventId, string Message)> Entries { get; } = [];

		public void AddProvider(ILoggerProvider provider) { }

		public ILogger CreateLogger(string categoryName) => new RecordingLogger(this, categoryName);

		public void Dispose() { }

		private sealed class RecordingLogger(RecordingLoggerFactory factory, string category) : ILogger
		{
			public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

			public bool IsEnabled(LogLevel logLevel) => true;

			public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
				Func<TState, Exception?, string> formatter) =>
				factory.Entries.Add((category, logLevel, eventId, formatter(state, exception)));
		}
	}

	private sealed class TestEnvironment : IWebHostEnvironment
	{
		public string WebRootPath { get; set; } = string.Empty;
		public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
		public string ApplicationName { get; set; } = "Tests";
		public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
		public string ContentRootPath { get; set; } = string.Empty;
		public string EnvironmentName { get; set; } = "Production";
	}
}
