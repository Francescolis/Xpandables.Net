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
		Assert.Equal(LogLevel.Error, entry.Level);
		Assert.Same(boom, entry.Exception);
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

	private sealed class RecordingLoggerFactory : ILoggerFactory
	{
		public List<LogEntry> Entries { get; } = [];

		public void AddProvider(ILoggerProvider provider) { }

		public ILogger CreateLogger(string categoryName) => new RecordingLogger(this, categoryName);

		public void Dispose() { }

		private sealed class RecordingLogger(RecordingLoggerFactory factory, string category) : ILogger
		{
			public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

			// Above Debug: the filter's "completed" message is not what these tests read.
			public bool IsEnabled(LogLevel logLevel) => logLevel > LogLevel.Debug;

			public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
				Func<TState, Exception?, string> formatter) =>
				factory.Entries.Add(new LogEntry(category, logLevel, eventId, formatter(state, exception), exception));
		}
	}
}
