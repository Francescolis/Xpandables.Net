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
