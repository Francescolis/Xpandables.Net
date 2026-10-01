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

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Mvc.Filters;

/// <summary>
/// Provides an ASP.NET Core result filter that processes controller action results, handling execution result headers
/// for HTTP responses.
/// </summary>
/// <remarks>This filter is intended for use in scenarios where controller actions may return execution results.
/// It automatically writes execution result headers. 
/// The filter always runs asynchronously and is typically registered as part of the
/// application's filter pipeline.</remarks>
public sealed class ControllerResultFilter : IAsyncAlwaysRunResultFilter
{
	// The header writer used when none is registered: stateless, shared.
	private static readonly ResultHeaderWriter s_defaultHeaderWriter = new();

	/// <inheritdoc/>
	/// <remarks>A failure becomes problem details with its status, as on the minimal API path; a success without a
	/// value becomes an empty response with its status. Both used to be serialized as the <see cref="Result"/>
	/// envelope itself.</remarks>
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
				context.Result = new ObjectResult(result.ToProblemDetails(context.HttpContext))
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
}
