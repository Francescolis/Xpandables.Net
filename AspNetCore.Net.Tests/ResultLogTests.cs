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

using System.Net;
using System.Results;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>A 4xx is the client's (Information, without the values it sent), a 5xx the server's (Error, with the exception).</summary>
public sealed class ResultLogTests
{
	[Fact] // defect: every failure was logged at Warning, with the values of its errors
	public async Task Filter_ClientFailure_IsInformation_WithTheKeysNotTheValues()
	{
		RecordingLoggerFactory loggers = new();
		DefaultHttpContext context = Context();

		_ = await new ResultEndpointFilter(loggers).InvokeAsync(
			new DefaultEndpointFilterInvocationContext(context),
			_ => ValueTask.FromResult<object?>(Result.Failure().WithError("email", "ada@example.org is taken")));

		LogEntry entry = Assert.Single(loggers.Entries);
		Assert.Equal("ResultMiddleware", entry.Category);
		Assert.Equal(LogLevel.Information, entry.Level);
		Assert.Equal(1, entry.EventId.Id);
		Assert.Contains("email", entry.Message, StringComparison.Ordinal);
		Assert.DoesNotContain("ada@example.org", entry.Message, StringComparison.Ordinal);
		Assert.Null(entry.Exception);
	}

	[Fact]
	public async Task Filter_ServerFailure_IsError_WithTheException()
	{
		RecordingLoggerFactory loggers = new();
		DefaultHttpContext context = Context();
		InvalidOperationException boom = new("boom");

		_ = await new ResultEndpointFilter(loggers).InvokeAsync(
			new DefaultEndpointFilterInvocationContext(context),
			_ => ValueTask.FromResult<object?>(Result.InternalServerError(boom)));

		LogEntry entry = Assert.Single(loggers.Entries);
		Assert.Equal(LogLevel.Error, entry.Level);
		Assert.Equal(2, entry.EventId.Id);
		Assert.Same(boom, entry.Exception);
	}

	[Fact]
	public async Task Middleware_UnhandledException_IsError_WithTheException()
	{
		RecordingLoggerFactory loggers = new();
		DefaultHttpContext context = Context();
		InvalidOperationException boom = new("boom");

		await new ResultMiddleware(loggers).InvokeAsync(context, _ => throw boom);

		LogEntry entry = Assert.Single(loggers.Entries);
		Assert.Equal("ResultMiddleware", entry.Category);
		Assert.Equal(LogLevel.Error, entry.Level);
		Assert.Same(boom, entry.Exception);
	}

	[Fact] // a failure without errors lists no keys
	public async Task Filter_ClientFailureWithoutErrors_IsInformation_WithAnEmptyKeyList()
	{
		RecordingLoggerFactory loggers = new();
		DefaultHttpContext context = Context();

		_ = await new ResultEndpointFilter(loggers).InvokeAsync(
			new DefaultEndpointFilterInvocationContext(context),
			_ => ValueTask.FromResult<object?>(Result.Failure(HttpStatusCode.NotFound)));

		LogEntry entry = Assert.Single(loggers.Entries);
		Assert.Equal(LogLevel.Information, entry.Level);
		Assert.EndsWith("(error keys: )", entry.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Filter_SuccessfulResult_IsDebug_Completed()
	{
		RecordingLoggerFactory loggers = new(LogLevel.Debug);
		DefaultHttpContext context = Context();

		_ = await new ResultEndpointFilter(loggers).InvokeAsync(
			new DefaultEndpointFilterInvocationContext(context),
			_ => ValueTask.FromResult<object?>(Result.Success()));

		LogEntry entry = Assert.Single(loggers.Entries);
		Assert.Equal(LogLevel.Debug, entry.Level);
		Assert.Equal(3, entry.EventId.Id);
	}

	[Fact] // the application chose the answer: an exception its mapper answers with a redirect is not logged
	public async Task Middleware_ExceptionMappedToARedirect_IsNotLogged()
	{
		RecordingLoggerFactory loggers = new();
		DefaultHttpContext context = Context();
		context.RequestServices = new ServiceCollection()
			.AddLogging()
			.AddProblemDetails()
			.AddSingleton<IExceptionStatusMapper>(new RedirectMapper())
			.BuildServiceProvider();

		await new ResultMiddleware(loggers).InvokeAsync(context, _ => throw new InvalidOperationException("moved"));

		Assert.Equal(StatusCodes.Status303SeeOther, context.Response.StatusCode);
		Assert.Empty(loggers.Entries);
	}

	[Fact] // a ResultException carrying a 404 is a client failure, whichever path answers it
	public async Task Middleware_ClientFailureException_IsInformation()
	{
		RecordingLoggerFactory loggers = new();
		DefaultHttpContext context = Context();

		await new ResultMiddleware(loggers).InvokeAsync(context, _ => throw new ResultException(Result.Failure(HttpStatusCode.NotFound)));

		LogEntry entry = Assert.Single(loggers.Entries);
		Assert.Equal(LogLevel.Information, entry.Level);
		Assert.Equal(1, entry.EventId.Id);
	}

	[Fact] // the validation failure of a minimal endpoint is logged once, as the MVC invalid-model 400 is
	public async Task ValidationFailureHttpResult_IsLoggedOnceAtInformation_WithTheKeysNotTheValues()
	{
		RecordingLoggerFactory loggers = new();
		using ServiceProvider services = new ServiceCollection()
			.AddLogging().AddSingleton<ILoggerFactory>(loggers).AddProblemDetails()
			.AddXResultEndpointValidator().AddXValidator<EndpointValidatorPassTests.Order, EndpointValidatorPassTests.OrderValidator>()
			.BuildServiceProvider();
		using IServiceScope scope = services.CreateScope();
		DefaultHttpContext context = new() { RequestServices = scope.ServiceProvider };
		context.Request.Method = "POST";
		context.Request.Path = "/orders";
		context.Response.Body = new MemoryStream();

		object? returned = await scope.ServiceProvider.GetRequiredService<IResultEndpointValidator>().ValidateAsync(
			new DefaultEndpointFilterInvocationContext(context, new EndpointValidatorPassTests.Order { Id = 0 }),
			static _ => ValueTask.FromResult<object?>("ran"));
		await Assert.IsAssignableFrom<IResult>(returned).ExecuteAsync(context);

		LogEntry entry = Assert.Single(loggers.Entries);
		Assert.Equal("ResultMiddleware", entry.Category);
		Assert.Equal(LogLevel.Information, entry.Level);
		Assert.Contains("error keys: id", entry.Message, StringComparison.Ordinal);
		Assert.DoesNotContain("required", entry.Message, StringComparison.Ordinal);
		Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
	}

	private static DefaultHttpContext Context()
	{
		DefaultHttpContext context = new()
		{
			RequestServices = new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider()
		};
		context.Request.Method = "POST";
		context.Request.Path = "/orders";
		context.Response.Body = new MemoryStream();
		return context;
	}

	private sealed record LogEntry(string Category, LogLevel Level, EventId EventId, string Message, Exception? Exception);

	private sealed class RedirectMapper : IExceptionStatusMapper
	{
		public bool TryGetStatusCode(Exception exception, out HttpStatusCode statusCode)
		{
			statusCode = HttpStatusCode.SeeOther;
			return true;
		}
	}

	private sealed class RecordingLoggerFactory(LogLevel minimum = LogLevel.Information) : ILoggerFactory
	{
		public List<LogEntry> Entries { get; } = [];

		public LogLevel Minimum { get; } = minimum;

		public void AddProvider(ILoggerProvider provider) { }

		public ILogger CreateLogger(string categoryName) => new RecordingLogger(this, categoryName);

		public void Dispose() { }

		private sealed class RecordingLogger(RecordingLoggerFactory factory, string category) : ILogger
		{
			public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

			// Information by default: the filter's "completed" message (Debug) is read only by the test that asks for it.
			public bool IsEnabled(LogLevel logLevel) => logLevel >= factory.Minimum;

			public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
				Func<TState, Exception?, string> formatter) =>
				factory.Entries.Add(new LogEntry(category, logLevel, eventId, formatter(state, exception), exception));
		}
	}
}
