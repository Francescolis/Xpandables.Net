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

namespace AspNetCore.Net.Tests;

using System.ComponentModel.DataAnnotations;
using System.Events.DomainEvents;
using System.Net;
using System.Results;
using System.Text;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>What the endpoint filter, the middleware and the writers answer.</summary>
public sealed class ResultHardeningTests
{
	private static DefaultHttpContext Context(Action<IServiceCollection>? configure = null, string environment = "Production")
	{
		ServiceCollection services = new();
		services.AddLogging();
		services.AddProblemDetails();
		services.AddSingleton<IWebHostEnvironment>(new AspNetCoreCorrectnessTests.TestEnvironment(environment));
		configure?.Invoke(services);

		DefaultHttpContext context = new() { RequestServices = services.BuildServiceProvider() };
		context.Response.Body = new MemoryStream();
		return context;
	}

	private static Task<object?> FilterAsync(HttpContext context, Func<HttpContext, object?> endpoint) =>
		new ResultEndpointFilter(NullLoggerFactory.Instance)
			.InvokeAsync(new DefaultEndpointFilterInvocationContext(context), invocation => ValueTask.FromResult(endpoint(invocation.HttpContext)))
			.AsTask();

	private static Task MiddlewareAsync(HttpContext context, RequestDelegate next) =>
		new ResultMiddleware(NullLoggerFactory.Instance).InvokeAsync(context, next);

	private static async Task<string> BodyAsync(HttpContext context)
	{
		context.Response.Body.Position = 0;
		using StreamReader reader = new(context.Response.Body, Encoding.UTF8, leaveOpen: true);
		return await reader.ReadToEndAsync();
	}

	[Fact] // defect: a 3xx was written as problem details, without its Location
	public async Task Filter_Redirect_IsAnEmptyBodyWithItsLocation()
	{
		DefaultHttpContext context = Context();

		object? returned = await FilterAsync(context, _ => Result.Success(HttpStatusCode.Found).WithLocation(new Uri("/orders/42", UriKind.Relative)));

		Assert.Same(Results.Empty, returned);
		Assert.Equal(StatusCodes.Status302Found, context.Response.StatusCode);
		Assert.Equal("/orders/42", context.Response.Headers.Location);
		Assert.Null(context.Response.ContentType);
		Assert.Equal(string.Empty, await BodyAsync(context));
	}

	[Theory] // a 204 and a 304 never carry a body, even when the result holds a value
	[InlineData(HttpStatusCode.NoContent)]
	[InlineData(HttpStatusCode.NotModified)]
	public async Task Filter_BodilessStatusWithAValue_IsAnEmptyBody(HttpStatusCode status)
	{
		DefaultHttpContext context = Context();

		object? returned = await FilterAsync(context, _ => Result.Success("ignored", status));

		Assert.Same(Results.Empty, returned);
		Assert.Equal((int)status, context.Response.StatusCode);
		Assert.Null(context.Response.ContentType);
	}

	[Theory] // Location is written for a 201 and a redirect only
	[InlineData(HttpStatusCode.Created, true)]
	[InlineData(HttpStatusCode.MovedPermanently, true)]
	[InlineData(HttpStatusCode.OK, false)]
	[InlineData(HttpStatusCode.Accepted, false)]
	public async Task HeaderWriter_Location_OnlyFor201And3xx(HttpStatusCode status, bool written)
	{
		DefaultHttpContext context = Context();

		await new ResultHeaderWriter().WriteAsync(context, Result.Success(status).WithLocation(new Uri("/x", UriKind.Relative)));

		Assert.Equal(written, context.Response.Headers.Location.Count == 1);
	}

	[Fact] // the application's mapping comes first
	public async Task Middleware_MappedException_AnswersTheMappedStatus()
	{
		DefaultHttpContext context = Context(services => services.AddSingleton<IExceptionStatusMapper>(new StatusMapper()));

		await MiddlewareAsync(context, _ => throw new OrderMissingException());

		Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
		Assert.Contains("\"status\":404", await BodyAsync(context), StringComparison.Ordinal);
	}

	[Fact] // defect: an ArgumentException deep in the server answered 400 with its message
	public async Task Middleware_UnmappedArgumentException_IsA500WithoutItsMessage()
	{
		DefaultHttpContext context = Context();

		await MiddlewareAsync(context, _ => throw new ArgumentException("column Secret is null"));

		Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
		Assert.DoesNotContain("Secret", await BodyAsync(context), StringComparison.Ordinal);
	}

	[Fact] // a lost append race is a conflict the client can retry
	public async Task Middleware_EventStreamConcurrency_IsAConflict()
	{
		DefaultHttpContext context = Context();

		await MiddlewareAsync(context, _ => throw new EventStreamConcurrencyException(Guid.NewGuid(), 3, 4));

		Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);
	}

	[Fact] // an exception the application answers with a redirect is written without problem details
	public async Task Middleware_ExceptionMappedToARedirect_IsAnEmptyBody()
	{
		DefaultHttpContext context = Context(services => services.AddSingleton<IExceptionStatusMapper>(new StatusMapper()));

		await MiddlewareAsync(context, _ => throw new OrderMovedException());

		Assert.Equal(StatusCodes.Status303SeeOther, context.Response.StatusCode);
		Assert.Equal(string.Empty, await BodyAsync(context));
	}

	[Fact] // the mapped status wins for a ValidationException too; its member errors stay in the body
	public async Task Middleware_MappedValidationException_AnswersTheMappedStatusWithItsErrors()
	{
		DefaultHttpContext context = Context(services => services.AddSingleton<IExceptionStatusMapper>(new FixedMapper(HttpStatusCode.UnprocessableContent)));

		await MiddlewareAsync(context, _ => throw new ValidationException(new ValidationResult("Name is required.", ["Name"]), null, null));

		string body = await BodyAsync(context);
		Assert.Equal(StatusCodes.Status422UnprocessableEntity, context.Response.StatusCode);
		Assert.Contains("\"status\":422", body, StringComparison.Ordinal);
		Assert.Contains("Name is required.", body, StringComparison.Ordinal);
	}

	[Fact] // the mapped status wins for a ResultException too; its errors and headers stay
	public async Task Middleware_MappedResultException_AnswersTheMappedStatusKeepingWhatItCarries()
	{
		DefaultHttpContext context = Context(services => services.AddSingleton<IExceptionStatusMapper>(new FixedMapper(HttpStatusCode.Conflict)));
		Result carried = Result.Failure(HttpStatusCode.NotFound).WithError("id", "No such order.");

		await MiddlewareAsync(context, _ => throw new ResultException(carried));

		string body = await BodyAsync(context);
		Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);
		Assert.Contains("\"status\":409", body, StringComparison.Ordinal);
		Assert.Contains("No such order.", body, StringComparison.Ordinal);
		Assert.Equal(HttpStatusCode.NotFound, carried.StatusCode);
	}

	[Fact] // defect: the filter wrote 499 to a client that was still there
	public async Task Filter_ClientClosedRequestOnALiveRequest_IsA500()
	{
		DefaultHttpContext context = Context();

		_ = await FilterAsync(context, _ => new OperationCanceledException().ToResult());

		Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
		Assert.Contains($"\"title\":\"{HttpStatusCode.InternalServerError.Title}\"", await BodyAsync(context), StringComparison.Ordinal);
	}

	[Fact]
	public async Task Filter_ClientClosedRequestOnALiveRequest_KeepsHeadersAndExtensions()
	{
		DefaultHttpContext context = Context();

		_ = await FilterAsync(context, _ => Result.Failure((HttpStatusCode)499)
			.WithHeader("X-Trace", "t-1")
			.WithExtension("traceKey", "k-7"));

		Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
		Assert.Equal("t-1", context.Response.Headers["X-Trace"]);
		string body = await BodyAsync(context);
		Assert.Contains("\"traceKey\"", body, StringComparison.Ordinal);
		Assert.Contains("k-7", body, StringComparison.Ordinal);
	}

	[Fact] // a 499 carried by a ResultException is the client's only when the client is gone
	public async Task Middleware_ResultExceptionWith499OnALiveRequest_IsA500()
	{
		DefaultHttpContext context = Context();

		await MiddlewareAsync(context, _ => throw new ResultException(Result.Failure((HttpStatusCode)499)));

		Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
	}

	[Fact]
	public async Task Middleware_MapperGiving499OnALiveRequest_IsA500()
	{
		DefaultHttpContext context = Context(services => services.AddSingleton<IExceptionStatusMapper>(new FixedMapper((HttpStatusCode)499)));

		await MiddlewareAsync(context, _ => throw new InvalidOperationException("boom"));

		Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
	}

	[Fact]
	public async Task Middleware_ResultExceptionWith499OnAnAbortedRequest_StaysA499()
	{
		DefaultHttpContext context = Context();
		context.RequestAborted = new CancellationToken(canceled: true);

		await MiddlewareAsync(context, _ => throw new ResultException(Result.Failure((HttpStatusCode)499)));

		Assert.Equal(499, context.Response.StatusCode);
	}

	[Fact]
	public async Task Filter_ClientClosedRequestOnAnAbortedRequest_StaysA499()
	{
		DefaultHttpContext context = Context();
		context.RequestAborted = new CancellationToken(canceled: true);

		_ = await FilterAsync(context, _ => new OperationCanceledException().ToResult());

		Assert.Equal(499, context.Response.StatusCode);
		Assert.StartsWith("application/problem+json", context.Response.ContentType, StringComparison.Ordinal);
	}

	[Fact] // defect: what the endpoint set before failing went out with the failure
	public async Task Filter_Failure_DropsWhatTheEndpointSetBefore()
	{
		DefaultHttpContext context = Context();

		_ = await FilterAsync(context, http =>
		{
			http.Response.Headers["X-Partial"] = "1";
			http.Response.StatusCode = StatusCodes.Status201Created;
			http.Response.Body.Write("partial,"u8);
			return Result.Failure(HttpStatusCode.Conflict);
		});

		Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);
		Assert.False(context.Response.Headers.ContainsKey("X-Partial"));
		Assert.StartsWith("{", await BodyAsync(context), StringComparison.Ordinal);
	}

	[Fact] // defect: the partial body and content type of the endpoint went out with the failure
	public async Task Middleware_Exception_DropsWhatTheEndpointSetBefore()
	{
		DefaultHttpContext context = Context();

		await MiddlewareAsync(context, async http =>
		{
			http.Response.Headers["X-Partial"] = "1";
			http.Response.ContentType = "text/csv";
			await http.Response.Body.WriteAsync("partial,"u8.ToArray());
			throw new InvalidOperationException("boom");
		});

		Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
		Assert.False(context.Response.Headers.ContainsKey("X-Partial"));
		Assert.StartsWith("application/problem+json", context.Response.ContentType, StringComparison.Ordinal);
		Assert.StartsWith("{", await BodyAsync(context), StringComparison.Ordinal);
	}

	[Fact] // a mapped redirect is written as the redirect, without what the endpoint set before
	public async Task Middleware_MappedRedirect_DropsWhatTheEndpointSetBefore()
	{
		DefaultHttpContext context = Context(services => services.AddSingleton<IExceptionStatusMapper>(new StatusMapper()));

		await MiddlewareAsync(context, async http =>
		{
			http.Response.Headers["X-Partial"] = "1";
			http.Response.StatusCode = StatusCodes.Status201Created;
			await http.Response.Body.WriteAsync("partial,"u8.ToArray());
			throw new OrderMovedException();
		});

		Assert.Equal(StatusCodes.Status303SeeOther, context.Response.StatusCode);
		Assert.False(context.Response.Headers.ContainsKey("X-Partial"));
		Assert.Equal(string.Empty, await BodyAsync(context));
	}

	[Fact] // a started response cannot be cleared: what was sent stays and the writer does not throw
	public async Task Filter_FailureOnAStartedResponse_LeavesTheResponseAsSent()
	{
		DefaultHttpContext context = Context();
		context.Features.Set<IHttpResponseFeature>(new StartedResponseFeature { Body = context.Response.Body });
		context.Response.Headers["X-Sent"] = "1";

		_ = await FilterAsync(context, _ => Result.Failure(HttpStatusCode.Conflict));

		Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
		Assert.Equal("1", context.Response.Headers["X-Sent"]);
		Assert.Equal(string.Empty, await BodyAsync(context));
	}

	[Fact] // the keys are the JSON names the client sent, a [JsonPropertyName] winning
	public async Task Validator_ErrorKeys_AreTheJsonNames()
	{
		DefaultHttpContext context = Context(services => services.AddXAspNetCoreNetTestsValidators().AddXValidatorProvider());
		ResultEndpointValidator sut = new(context.RequestServices.GetRequiredService<IValidatorProvider>());

		object? outcome = await sut.ValidateAsync(
			new DefaultEndpointFilterInvocationContext(context, new JsonNamedOrder()),
			static _ => ValueTask.FromResult<object?>("endpoint"));
		await Assert.IsAssignableFrom<IResult>(outcome).ExecuteAsync(context);

		string body = await BodyAsync(context);
		Assert.Contains("\"order_reference\":[", body, StringComparison.Ordinal);
		Assert.Contains("\"customerName\":[", body, StringComparison.Ordinal);
		Assert.Contains("\"lines[0].quantity\":[", body, StringComparison.Ordinal);
	}

	[Theory] // the mediator's validation exception answers with the same keys; a null policy keeps the declared names
	[InlineData(true, "customerName")]
	[InlineData(false, "CustomerName")]
	public async Task Middleware_ValidationException_KeysFollowTheJsonOptions(bool camelCase, string key)
	{
		DefaultHttpContext context = Context(services => services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(options =>
		{
			if (!camelCase)
			{
				options.SerializerOptions.PropertyNamingPolicy = null;
			}
		}));

		await MiddlewareAsync(context, _ => throw new MultipleValidationException([new ValidationResult("required", ["CustomerName"])]));

		Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
		Assert.Contains($"\"{key}\":[", await BodyAsync(context), StringComparison.Ordinal);
	}

	[Theory] // a ValidationException wrapped in an AggregateException (a mapped 4xx) gets the same keys as a bare one
	[InlineData(true, "customerName")]
	[InlineData(false, "CustomerName")]
	public async Task Middleware_WrappedValidationException_KeysFollowTheJsonOptions(bool camelCase, string key)
	{
		DefaultHttpContext context = Context(services => services.AddSingleton<IExceptionStatusMapper>(new FixedMapper(HttpStatusCode.BadRequest)).Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(options =>
		{
			if (!camelCase)
			{
				options.SerializerOptions.PropertyNamingPolicy = null;
			}
		}));

		await MiddlewareAsync(context, _ => throw new AggregateException(
			new ValidationException(new ValidationResult("required", ["CustomerName"]), null, null)));

		Assert.Contains($"\"{key}\":[", await BodyAsync(context), StringComparison.Ordinal);
	}

	public sealed record JsonNamedOrder : IRequiresValidation
	{
		[Required, JsonPropertyName("order_reference")] public string? Reference { get; init; }

		[Required] public string? CustomerName { get; init; }
	}

	[RunsAfterFailedAttributes]
	public sealed class JsonNamedOrderLines : Validator<JsonNamedOrder>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(JsonNamedOrder instance) =>
			[new ValidationResult("The quantity must be positive.", ["Lines[0].Quantity"])];
	}

	private sealed class FixedMapper(HttpStatusCode statusCode) : IExceptionStatusMapper
	{
		public bool TryGetStatusCode(Exception exception, out HttpStatusCode mapped)
		{
			mapped = statusCode;
			return true;
		}
	}

	private sealed class StartedResponseFeature : HttpResponseFeature
	{
		public override bool HasStarted => true;
	}

	private sealed class OrderMissingException : Exception;

	private sealed class OrderMovedException : Exception;

	private sealed class StatusMapper : IExceptionStatusMapper
	{
		public bool TryGetStatusCode(Exception exception, out HttpStatusCode statusCode)
		{
			statusCode = exception switch
			{
				OrderMissingException => HttpStatusCode.NotFound,
				OrderMovedException => HttpStatusCode.SeeOther,
				_ => default,
			};
			return statusCode != default;
		}
	}
}
