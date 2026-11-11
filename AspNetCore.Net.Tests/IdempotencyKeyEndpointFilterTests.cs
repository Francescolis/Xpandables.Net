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
using System.Handlers;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace AspNetCore.Net.Tests;

/// <summary>A5: the header reaches the command through the generated setter; a missing or invalid key is 400.</summary>
public sealed class IdempotencyKeyEndpointFilterTests
{
	private static readonly EndpointFilterDelegate Echo = static context => ValueTask.FromResult(context.Arguments[0]);

	private static ServiceProvider Services() => new ServiceCollection()
		.AddXIdempotencyKey<PayInvoice>(static (request, key) => request with { IdempotencyKey = key })
		.BuildServiceProvider();

	private static DefaultHttpContext Context(IServiceProvider services, params string[] keys)
	{
		var context = new DefaultHttpContext { RequestServices = services };
		if (keys.Length > 0)
		{
			context.Request.Headers[IdempotencyKeyEndpointFilter.HeaderName] = new StringValues(keys);
		}

		return context;
	}

	[Fact]
	public async Task HeaderKey_IsSetIntoTheRequest()
	{
		using ServiceProvider services = Services();

		object? outcome = await new IdempotencyKeyEndpointFilter().InvokeAsync(
			new DefaultEndpointFilterInvocationContext(Context(services, "pay-42"), new PayInvoice("inv")), Echo);

		Assert.Equal("pay-42", Assert.IsType<PayInvoice>(outcome).IdempotencyKey);
	}

	[Theory]
	[InlineData]
	[InlineData("")]
	[InlineData("has space")]
	[InlineData("a", "b")]
	public async Task MissingOrInvalidHeader_Is400_AndTheEndpointDoesNotRun(params string[] keys)
	{
		using ServiceProvider services = Services();
		bool ran = false;

		object? outcome = await new IdempotencyKeyEndpointFilter().InvokeAsync(
			new DefaultEndpointFilterInvocationContext(Context(services, keys), new PayInvoice("inv")),
			_ =>
			{
				ran = true;
				return ValueTask.FromResult<object?>("ran");
			});

		Assert.False(ran);
		Assert.Equal(
			StatusCodes.Status400BadRequest,
			Assert.IsAssignableFrom<IStatusCodeHttpResult>(outcome).StatusCode);
	}

	[Fact] // one header value holding a comma is one key, and a comma is visible ASCII
	public async Task HeaderValueWithAComma_IsOneKey()
	{
		using ServiceProvider services = Services();

		object? outcome = await new IdempotencyKeyEndpointFilter().InvokeAsync(
			new DefaultEndpointFilterInvocationContext(Context(services, "a,b"), new PayInvoice("inv")), Echo);

		Assert.Equal("a,b", Assert.IsType<PayInvoice>(outcome).IdempotencyKey);
	}

	[Fact]
	public async Task NullArgument_IsSkipped()
	{
		using ServiceProvider services = Services();

		object? outcome = await new IdempotencyKeyEndpointFilter().InvokeAsync(
			new DefaultEndpointFilterInvocationContext(Context(services, "pay-7"), null, new PayInvoice("inv")),
			static context => ValueTask.FromResult(context.Arguments[1]));

		Assert.Equal("pay-7", Assert.IsType<PayInvoice>(outcome).IdempotencyKey);
	}

	[Fact] // the setter is looked up by the argument's exact type
	public async Task SubtypeOfARegisteredRequest_IsLeftAlone()
	{
		using ServiceProvider services = new ServiceCollection()
			.AddXIdempotencyKey<Transfer>(static (request, key) => request with { IdempotencyKey = key })
			.BuildServiceProvider();

		object? outcome = await new IdempotencyKeyEndpointFilter().InvokeAsync(
			new DefaultEndpointFilterInvocationContext(Context(services), new UrgentTransfer()), Echo);

		Assert.Equal("", Assert.IsType<UrgentTransfer>(outcome).IdempotencyKey);
	}

	[Theory] // through the minimal API pipeline: the header binds, its absence is 400 problem details
	[InlineData("pay-42")]
	[InlineData(null)]
	public async Task WithXIdempotencySupport_EndToEnd(string? key)
	{
		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
		builder.Services.AddXIdempotencyKey<PayInvoice>(static (request, key) => request with { IdempotencyKey = key });
		using WebApplication app = builder.Build();
		app.MapPost("/pay", static (PayInvoice invoice) => invoice.IdempotencyKey).WithXIdempotencySupport();
		RouteEndpoint endpoint = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
			.OfType<RouteEndpoint>().Single(endpoint => endpoint.RoutePattern.RawText == "/pay");
		DefaultHttpContext context = Context(app.Services, key is null ? [] : [key]);
		context.Request.Method = HttpMethods.Post;
		context.Request.ContentType = "application/json";
		context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("""{"invoice":"inv"}"""));
		context.Features.Set<IHttpRequestBodyDetectionFeature>(new WithBody());
		context.Response.Body = new MemoryStream();
		context.SetEndpoint(endpoint);

		await endpoint.RequestDelegate!(context);

		string body = Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
		if (key is not null)
		{
			Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
			Assert.Equal(key, body);
		}
		else
		{
			Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
			Assert.StartsWith("application/problem+json", context.Response.ContentType, StringComparison.Ordinal);
			Assert.Contains($"\"{IdempotencyKeyEndpointFilter.HeaderName}\"", body, StringComparison.Ordinal);
			Assert.Contains("visible ASCII", body, StringComparison.Ordinal);
		}
	}

	[Fact] // the documented shape: the body cannot choose the scope, the endpoint sets it from the authenticated user
	public async Task JsonBody_CarryingIdempotencyScope_DoesNotSetIt()
	{
		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
		builder.Services.AddXIdempotencyKey<ScopedOrder>(
			static (request, key) => request with { IdempotencyKey = key });
		using WebApplication app = builder.Build();
		app.MapPost("/orders", static (ScopedOrder order, ClaimsPrincipal user) =>
			{
				ScopedOrder scoped = order with { IdempotencyScope = user.FindFirstValue(ClaimTypes.NameIdentifier) };
				return $"{order.IdempotencyScope ?? "none"}|{scoped.IdempotencyScope}";
			})
			.WithXIdempotencySupport();
		RouteEndpoint endpoint = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
			.OfType<RouteEndpoint>().Single(endpoint => endpoint.RoutePattern.RawText == "/orders");
		DefaultHttpContext context = Context(app.Services, "invoice-42");
		context.User = new ClaimsPrincipal(
			new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "tenant-b")], "test"));
		context.Request.Method = HttpMethods.Post;
		context.Request.ContentType = "application/json";
		context.Request.Body = new MemoryStream(
			Encoding.UTF8.GetBytes("""{"item":"x","idempotencyScope":"tenant-a"}"""));
		context.Features.Set<IHttpRequestBodyDetectionFeature>(new WithBody());
		context.Response.Body = new MemoryStream();
		context.SetEndpoint(endpoint);

		await endpoint.RequestDelegate!(context);

		Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
		Assert.Equal("none|tenant-b", Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray()));
	}

	/// <summary>A server reports that the request has a body; a bare context does not.</summary>
	private sealed class WithBody : IHttpRequestBodyDetectionFeature
	{
		public bool CanHaveBody => true;
	}

	[Fact]
	public async Task RequestWithoutASetter_IsLeftAlone()
	{
		using ServiceProvider services = Services();

		object? outcome = await new IdempotencyKeyEndpointFilter().InvokeAsync(
			new DefaultEndpointFilterInvocationContext(Context(services), new KeyedByBody("ref-1")), Echo);

		Assert.Equal("ref-1", Assert.IsType<KeyedByBody>(outcome).IdempotencyKey);
	}

	[Fact]
	public void AddXIdempotencyKey_CalledTwice_RegistersOneSetter()
	{
		var services = new ServiceCollection();

		services.AddXIdempotencyKey<PayInvoice>(static (request, key) => request with { IdempotencyKey = key });
		int count = services.Count;
		services.AddXIdempotencyKey<PayInvoice>(static (request, key) => request with { IdempotencyKey = key });

		Assert.Equal(count, services.Count);
	}
}

public record Transfer : IIdempotentRequest
{
	public string IdempotencyKey { get; init; } = "";
}

public sealed record UrgentTransfer : Transfer;

/// <summary>The README's request: the scope is the application's, never the body's.</summary>
public sealed record ScopedOrder(string Item)
	: IRequest<string>, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork
{
	public string IdempotencyKey { get; init; } = "";

	[JsonIgnore]
	public string? IdempotencyScope { get; init; }
}

/// <summary>Computes its key from the body: no setter, no header.</summary>
public sealed record KeyedByBody(string Reference) : IIdempotentRequest
{
	public string IdempotencyKey => Reference;
}
