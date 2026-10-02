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
		Assert.Single(options.Filters, filter => filter is TypeFilterAttribute { ImplementationType.Name: "ControllerResultValidationFilterAttribute" });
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
		HttpValidationProblemDetails problem = Assert.IsType<HttpValidationProblemDetails>(objectResult.Value);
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

	private static HttpContext CreateContext()
	{
		ServiceCollection services = new();
		services.AddLogging();
		services.AddProblemDetails();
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
