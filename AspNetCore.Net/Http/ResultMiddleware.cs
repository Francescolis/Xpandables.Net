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
using System.Reflection;
using System.Results;

using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Provides middleware for handling exceptions in minimal API endpoints by converting them into standardized HTTP
/// problem details responses.
/// </summary>
/// <remarks>This middleware should be registered in the application's request pipeline to ensure that unhandled
/// exceptions are consistently translated into problem details responses, provided the HTTP response has not already
/// started. It is intended for use with minimal API scenarios and implements the IMiddleware interface for integration
/// with ASP.NET Core's middleware infrastructure.</remarks>
public sealed class ResultMiddleware : IMiddleware
{
	private readonly ILogger _logger;
	private readonly IProblemDetailsService _problemDetailsService;

	/// <summary>
	/// Initializes a new instance of the <see cref="ResultMiddleware"/> class.
	/// </summary>
	/// <param name="loggerFactory">The logger factory used to create a logger with the
	/// <c>"ResultMiddleware"</c> category name.</param>
	/// <param name="problemDetailsService">The problem details service used to write problem details responses.</param>
	public ResultMiddleware(ILoggerFactory loggerFactory, IProblemDetailsService problemDetailsService)
	{
		ArgumentNullException.ThrowIfNull(loggerFactory);
		ArgumentNullException.ThrowIfNull(problemDetailsService);

		_logger = loggerFactory.CreateLogger(ResultLog.CategoryName);
		_problemDetailsService = problemDetailsService;
	}

	/// <inheritdoc/>
	public async Task InvokeAsync(HttpContext context, RequestDelegate next)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(next);

		try
		{
			await next(context).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (Exception exception)
			when (!context.Response.HasStarted)
		{
			if (exception is TargetInvocationException targetInvocation)
			{
				exception = targetInvocation.InnerException ?? targetInvocation;
			}

			ResultLog.LogUnhandledException(
				_logger,
				context.Request.Method,
				context.Request.Path,
				exception);

			Result result = exception switch
			{
				BadHttpRequestException badHttpRequestException => badHttpRequestException.ToResult(context),
				ResultException resultException => resultException.Result,
				_ => ToResult(exception, context)
			};

			await ResultFailureWriter
				.WriteAsync(context, result, exception, _problemDetailsService)
				.ConfigureAwait(false);
		}
	}

	/// <summary>
	/// Converts an unhandled exception into its failure result, with the exception message only in development.
	/// </summary>
	/// <remarks>The environment is the host's (<see cref="IWebHostEnvironment"/>), not a guess from environment
	/// variables: the variable-based check treated a process without <c>DOTNET_ENVIRONMENT</c> or
	/// <c>ASPNETCORE_ENVIRONMENT</c> — a container, by default — as development, and sent raw exception messages
	/// (connection strings, file paths) to clients in the problem title.</remarks>
	private static Result ToResult(Exception exception, HttpContext context)
	{
		bool isDevelopment = context.RequestServices.GetService<IWebHostEnvironment>()?.IsDevelopment() ?? false;
		HttpStatusCode statusCode = exception.GetHttpStatusCode();

		return exception.ToResult(statusCode, isDevelopment ? exception.Message : statusCode.Title);
	}
}
