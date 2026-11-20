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
using System.Text.Json;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCore.Net.Tests;

/// <summary>
/// .NET 11 runs the endpoint filters when parameter binding fails (ThrowOnBadRequest false): the result filter writes the
/// failure as problem details instead of an empty 400, and the filters that read arguments do not read partly bound ones.
/// </summary>
public sealed class BindingFailureFilterTests
{
	private static async Task<WebApplication> StartAsync(Action<WebApplication> map)
	{
		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
		builder.WebHost.UseTestServer();
		builder.Services.Configure<RouteHandlerOptions>(static options => options.ThrowOnBadRequest = false);
		builder.Services.AddXResultEndpointValidator();

		WebApplication app = builder.Build();
		map(app);
		await app.StartAsync();
		return app;
	}

	private static async Task<(HttpStatusCode Status, string? ContentType, JsonElement Body)> GetAsync(WebApplication app, string path)
	{
		using HttpClient client = app.GetTestClient();
		using HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative));
		string text = await response.Content.ReadAsStringAsync();
		JsonElement body = text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
		return (response.StatusCode, response.Content.Headers.ContentType?.MediaType, body);
	}

	[Fact]
	public async Task RouteValueThatDoesNotParse_IsProblemDetails()
	{
		bool handled = false;
		await using WebApplication app = await StartAsync(app => app
			.MapGet("/orders/{id}", (int id) => { handled = true; return id; })
			.WithXResultSupport());

		(HttpStatusCode status, string? contentType, JsonElement body) = await GetAsync(app, "/orders/abc");

		Assert.Equal(HttpStatusCode.BadRequest, status);
		Assert.Equal("application/problem+json", contentType);
		Assert.Equal(400, body.GetProperty("status").GetInt32());
		Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("title").GetString()));
		Assert.False(handled);
	}

	[Fact]
	public async Task MissingRequiredQueryValue_IsProblemDetails()
	{
		await using WebApplication app = await StartAsync(app => app
			.MapGet("/orders", ([FromQuery] int page) => page)
			.WithXResultSupport());

		(HttpStatusCode status, string? contentType, JsonElement body) = await GetAsync(app, "/orders");

		Assert.Equal(HttpStatusCode.BadRequest, status);
		Assert.Equal("application/problem+json", contentType);
		Assert.Equal(400, body.GetProperty("status").GetInt32());
	}

	[Fact]
	public async Task BoundRequest_StillReachesTheHandler()
	{
		await using WebApplication app = await StartAsync(app => app
			.MapGet("/orders/{id}", (int id) => id)
			.WithXResultSupport());

		(HttpStatusCode status, _, JsonElement body) = await GetAsync(app, "/orders/42");

		Assert.Equal(HttpStatusCode.OK, status);
		Assert.Equal(42, body.GetInt32());
	}

	[Fact]
	public async Task ValidationFilterOutside_DoesNotValidatePartlyBoundArguments()
	{
		// The validation filter is the outer one here: it passes the failed request on, and the result filter writes it.
		await using WebApplication app = await StartAsync(app => app
			.MapGet("/orders/{id}", (int id) => id)
			.WithXValidationSupport()
			.WithXResultSupport());

		(HttpStatusCode status, string? contentType, _) = await GetAsync(app, "/orders/abc");

		Assert.Equal(HttpStatusCode.BadRequest, status);
		Assert.Equal("application/problem+json", contentType);
	}

	[Fact]
	public async Task IdempotencyFilter_PassesABindingFailureOnWithoutReadingTheHeader()
	{
		using ServiceProvider services = new ServiceCollection()
			.AddXIdempotencyKey<PayInvoice>(static (request, key) => request with { IdempotencyKey = key })
			.BuildServiceProvider();
		var context = new DefaultHttpContext { RequestServices = services };
		context.Response.StatusCode = StatusCodes.Status400BadRequest;
		object passedOn = new();

		// No Idempotency-Key header: on a bound request this is a 400 of the filter's own; here the request already failed.
		object? outcome = await new IdempotencyKeyEndpointFilter().InvokeAsync(
			new DefaultEndpointFilterInvocationContext(context, new PayInvoice("inv")),
			_ => ValueTask.FromResult<object?>(passedOn));

		Assert.Same(passedOn, outcome);
	}

	[Fact]
	public async Task ValidationFilter_PassesABindingFailureOnWithoutResolvingTheValidator()
	{
		// No IResultEndpointValidator registered: resolving it would throw.
		var context = new DefaultHttpContext { RequestServices = new ServiceCollection().BuildServiceProvider() };
		context.Response.StatusCode = StatusCodes.Status400BadRequest;
		object passedOn = new();

		object? outcome = await new ResultEndpointValidationFilter().InvokeAsync(
			new DefaultEndpointFilterInvocationContext(context, new object()),
			_ => ValueTask.FromResult<object?>(passedOn));

		Assert.Same(passedOn, outcome);
	}
}
