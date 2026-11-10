/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Net;
using System.Results;
using System.Text;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace AspNetCore.Mvc.Tests;

/// <summary>The MVC path: binder messages gated by environment, the result's status written, redirects, 204 and 499.</summary>
public sealed class MvcHardeningTests
{
	[Theory] // defect: the JSON parser's message (CLR types, positions) went to every client
	[InlineData("Production", false)]
	[InlineData("Development", true)]
	public async Task ApiController_JsonError_EchoesTheParserMessageOnlyInDevelopment(string environment, bool echoed)
	{
		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = environment });
		builder.WebHost.UseUrls("http://127.0.0.1:0");
		builder.Logging.ClearProviders();
		builder.Services.AddControllers().AddApplicationPart(typeof(MvcHardeningTests).Assembly);
		builder.Services.AddXControllerResultMvcOptions();
		await using WebApplication app = builder.Build();
		app.MapControllers();
		await app.StartAsync();

		using HttpClient http = new() { BaseAddress = new Uri(app.Urls.First()) };
		using StringContent content = new("""{"quantity":"many"}""", Encoding.UTF8, "application/json");
		using HttpResponseMessage response = await http.PostAsync(new Uri("/gated-orders", UriKind.Relative), content);
		string body = await response.Content.ReadAsStringAsync();
		await app.StopAsync();

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
		Assert.Contains("$.quantity", body, StringComparison.Ordinal);
		Assert.Equal(echoed, body.Contains("System.Int32", StringComparison.Ordinal));
	}

	[Fact] // defect: Ok(result) kept 200 over the result's 201
	public async Task Filter_TheResultsStatus_WinsOverTheActionResults()
	{
		ResultExecutingContext executing = Executing(new OkObjectResult(Result.Created("order")));

		await new ControllerResultFilter().OnResultExecutionAsync(executing, () => Task.FromResult<ResultExecutedContext>(null!));

		ObjectResult objectResult = Assert.IsAssignableFrom<ObjectResult>(executing.Result);
		Assert.Equal(StatusCodes.Status201Created, objectResult.StatusCode);
		Assert.Equal("order", objectResult.Value);
	}

	[Fact] // a redirect is its status and Location, never problem details
	public async Task Filter_Redirect_IsAStatusCodeResult()
	{
		ResultExecutingContext executing = Executing(new ObjectResult(Result.Success(HttpStatusCode.Found).WithLocation(new Uri("/orders/42", UriKind.Relative))));

		await new ControllerResultFilter().OnResultExecutionAsync(executing, () => Task.FromResult<ResultExecutedContext>(null!));

		Assert.Equal(StatusCodes.Status302Found, Assert.IsType<StatusCodeResult>(executing.Result).StatusCode);
		Assert.Equal("/orders/42", executing.HttpContext.Response.Headers.Location);
	}

	[Fact] // a 204 never carries a body
	public async Task Filter_NoContentWithAValue_IsAStatusCodeResult()
	{
		ResultExecutingContext executing = Executing(new ObjectResult(Result.Success("ignored", HttpStatusCode.NoContent)));

		await new ControllerResultFilter().OnResultExecutionAsync(executing, () => Task.FromResult<ResultExecutedContext>(null!));

		Assert.Equal(StatusCodes.Status204NoContent, Assert.IsType<StatusCodeResult>(executing.Result).StatusCode);
	}

	[Fact] // a 499 on a live request is a server failure
	public async Task Filter_ClientClosedRequestOnALiveRequest_IsA500()
	{
		ResultExecutingContext executing = Executing(new ObjectResult(new OperationCanceledException().ToResult()));

		await new ControllerResultFilter().OnResultExecutionAsync(executing, () => Task.FromResult<ResultExecutedContext>(null!));

		Assert.Equal(StatusCodes.Status500InternalServerError, Assert.IsAssignableFrom<ObjectResult>(executing.Result).StatusCode);
	}

	private static ResultExecutingContext Executing(IActionResult actionResult)
	{
		ServiceCollection services = new();
		services.AddLogging();
		services.AddProblemDetails();
		services.AddSingleton<IWebHostEnvironment>(new TestEnvironment());
		DefaultHttpContext context = new() { RequestServices = services.BuildServiceProvider() };
		context.Response.Body = new MemoryStream();
		return new(new ActionContext(context, new RouteData(), new ActionDescriptor()), [], actionResult, controller: new object());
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

[ApiController]
[Route("gated-orders")]
public sealed class GatedOrdersController : ControllerBase
{
	[HttpPost]
	public IActionResult Create(GatedOrder order) => Ok(order);
}

public sealed record GatedOrder
{
	public int Quantity { get; init; }
}
