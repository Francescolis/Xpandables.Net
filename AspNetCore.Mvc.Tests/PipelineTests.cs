using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AspNetCore.Mvc.Tests;

/// <summary>Final review: the real MVC pipeline, on Kestrel (port 0), not the factory and the filter called by hand.</summary>
public sealed class PipelineTests
{
	[Fact] // ModelStateInvalidFilter, then ControllerResultFilter, once: one problem details response
	public async Task ApiController_InvalidModel_IsOneProblemDetailsResponse()
	{
		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
		builder.WebHost.UseUrls("http://127.0.0.1:0");
		builder.Logging.ClearProviders();
		builder.Services.AddControllers().AddApplicationPart(typeof(PipelineTests).Assembly);
		builder.Services.AddXControllerResultMvcOptions();
		await using WebApplication app = builder.Build();
		app.MapControllers();
		await app.StartAsync();

		using HttpClient http = new() { BaseAddress = new Uri(app.Urls.First()) };
		using HttpResponseMessage response = await http.PostAsJsonAsync("/pipeline-orders", new { Name = "" });
		string body = await response.Content.ReadAsStringAsync();
		await app.StopAsync();

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
		Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
		using JsonDocument json = JsonDocument.Parse(body);
		Assert.True(json.RootElement.GetProperty("errors").TryGetProperty("Name", out _), body);
		Assert.True(json.RootElement.TryGetProperty("traceId", out _), body);
	}
}

[ApiController]
[Route("pipeline-orders")]
public sealed class PipelineOrdersController : ControllerBase
{
	[HttpPost]
	public IActionResult Create(PipelineOrder order) => Ok(order);
}

public sealed record PipelineOrder
{
	[Required]
	public string? Name { get; init; }
}
