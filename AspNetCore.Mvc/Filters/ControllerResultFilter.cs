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
using System.Diagnostics;
using System.Results;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Mvc.Filters;

/// <summary>
/// An ASP.NET Core result filter that writes a <see cref="Result"/> returned by a controller action: its status,
/// location and headers, then its value or its problem details.
/// </summary>
/// <remarks>It acts on an <see cref="ObjectResult"/> whose value is a <see cref="Result"/> and leaves any other action
/// result alone. The headers are written by the registered <see cref="IResultHeaderWriter"/>, or by
/// <see cref="ResultHeaderWriter"/> when none is registered. As an <see cref="IAsyncAlwaysRunResultFilter"/>, it runs
/// even when another filter short-circuits the action. <c>AddXControllerResultMvcOptions()</c> registers it as a global
/// filter.</remarks>
public sealed class ControllerResultFilter : IAsyncAlwaysRunResultFilter
{
	// The header writer used when none is registered: stateless, shared.
	private static readonly ResultHeaderWriter s_defaultHeaderWriter = new();

	/// <inheritdoc/>
	/// <remarks>A failure becomes problem details with its status, as on the minimal API path; a success without a
	/// value becomes an empty response with its status; a success with a value is written as that value. The
	/// <see cref="Result"/> envelope itself is never serialized.</remarks>
	public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(next);

		if (context.Result is ObjectResult { Value: Result result } objectResult)
		{
			IResultHeaderWriter headerWriter = context.HttpContext.RequestServices.GetService<IResultHeaderWriter>()
				?? s_defaultHeaderWriter;

			await headerWriter
				.WriteAsync(context.HttpContext, result)
				.ConfigureAwait(false);

			int statusCode = (int)result.StatusCode;

			if (!result.IsSuccess)
			{
				context.Result = new ObjectResult(ToProblemDetails(context.HttpContext, result))
				{
					StatusCode = statusCode
				};
			}
			else if (result.GetObjectValue() is { } value)
			{
				objectResult.Value = value;
				objectResult.StatusCode ??= statusCode;
			}
			else
			{
				context.Result = new StatusCodeResult(statusCode);
			}
		}

		await next().ConfigureAwait(false);
	}

	/// <summary>
	/// The problem details of <paramref name="result"/>, finished as the minimal API path finishes them: a
	/// <c>traceId</c>, then the application's <see cref="ProblemDetailsOptions.CustomizeProblemDetails"/>.
	/// </summary>
	/// <remarks>A validation failure is MVC's <see cref="ValidationProblemDetails"/>, which MVC's XML formatters write
	/// (they wrap it and <see cref="ProblemDetails"/> only); it serializes to the same JSON as
	/// <see cref="HttpValidationProblemDetails"/>, which AspNetCore.Net uses for Native AOT, a concern MVC does not
	/// have.</remarks>
	private static ProblemDetails ToProblemDetails(HttpContext httpContext, Result result)
	{
		ProblemDetails problem = result.ToProblemDetails(httpContext);
		if (problem is HttpValidationProblemDetails validation and not ValidationProblemDetails)
		{
			ValidationProblemDetails mvc = new(validation.Errors)
			{
				Type = validation.Type,
				Title = validation.Title,
				Status = validation.Status,
				Detail = validation.Detail,
				Instance = validation.Instance,
			};

			foreach (KeyValuePair<string, object?> extension in validation.Extensions)
			{
				mvc.Extensions[extension.Key] = extension.Value;
			}

			problem = mvc;
		}

		_ = problem.Extensions.TryAdd("traceId", Activity.Current?.Id ?? httpContext.TraceIdentifier);

		if (httpContext.RequestServices.GetService<IOptions<ProblemDetailsOptions>>()?.Value.CustomizeProblemDetails is { } customize)
		{
			customize(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem, Exception = result.Exception });
		}

		return problem;
	}
}
