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
using System.Results;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Provides an endpoint filter that processes execution results for minimal API endpoints.
/// </summary>
/// <remarks>This filter handles responses of type <see cref="Result"/> by writing execution headers and
/// returning the underlying value. The filter is intended for use in minimal API pipelines to standardize
/// result handling and response formatting.</remarks>
public sealed class ResultEndpointFilter : IEndpointFilter
{
	private readonly ILogger _logger;
	private readonly IProblemDetailsService _problemDetailsService;

	/// <summary>
	/// Initializes a new instance of the <see cref="ResultEndpointFilter"/> class.
	/// </summary>
	/// <param name="loggerFactory">The logger factory used to create a logger with the
	/// <c>"ResultMiddleware"</c> category name.</param>
	/// <param name="problemDetailsService">The problem details service used to write problem details responses.</param>
	public ResultEndpointFilter(ILoggerFactory loggerFactory, IProblemDetailsService problemDetailsService)
	{
		ArgumentNullException.ThrowIfNull(loggerFactory);
		ArgumentNullException.ThrowIfNull(problemDetailsService);

		_logger = loggerFactory.CreateLogger(ResultLog.CategoryName);
		_problemDetailsService = problemDetailsService;
	}

	/// <inheritdoc/>
	[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1873:Avoid potentially expensive logging", Justification = "The argument is built under IsEnabled(LogLevel.Warning), the level LogResultFailure declares; the analyzer does not read the level of a source-generated log method.")]
	public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(next);

		object? objectResult = await next(context).ConfigureAwait(false);

		if (objectResult is Result result)
		{
			if (!result.IsSuccess)
			{
				// The message renders the exception or every error: built only when it will be written.
				if (_logger.IsEnabled(LogLevel.Warning))
				{
					ResultLog.LogResultFailure(
						_logger,
						context.HttpContext.Request.Method,
						context.HttpContext.Request.Path,
						result.StatusCode,
						result.Exception?.ToString() ?? result.Errors.ToString());
				}

				await ResultFailureWriter
					.WriteAsync(context.HttpContext, result, result.Exception, _problemDetailsService)
					.ConfigureAwait(false);

				return Results.Empty;
			}

			IResultHeaderWriter headerWriter = context.HttpContext.RequestServices.GetService<IResultHeaderWriter>()
				?? new ResultHeaderWriter();

			await headerWriter
				.WriteAsync(context.HttpContext, result)
				.ConfigureAwait(false);

			ResultLog.LogResultCompleted(
				_logger,
				context.HttpContext.Request.Method,
				context.HttpContext.Request.Path,
				result.StatusCode);

			if (result.GetObjectValue() is not null)
			{
				objectResult = result.GetObjectValue();
			}
			else
			{
				return Results.Empty;
			}
		}

		return objectResult;
	}
}
