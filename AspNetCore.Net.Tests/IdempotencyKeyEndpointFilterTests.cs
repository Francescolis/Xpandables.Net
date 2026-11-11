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

using Microsoft.AspNetCore.Http;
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

	private static DefaultHttpContext Context(ServiceProvider services, params string[] keys)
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
		Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsAssignableFrom<IStatusCodeHttpResult>(outcome).StatusCode);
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

/// <summary>Computes its key from the body: no setter, no header.</summary>
public sealed record KeyedByBody(string Reference) : IIdempotentRequest
{
	public string IdempotencyKey => Reference;
}
