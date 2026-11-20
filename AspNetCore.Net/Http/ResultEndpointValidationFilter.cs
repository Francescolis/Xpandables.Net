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
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Provides an endpoint filter that validates minimal API arguments using the registered validator service.
/// </summary>
/// <remarks>This filter delegates validation to the <see cref="IResultEndpointValidator"/> resolved from the request's
/// service provider (registered by <c>AddXResultEndpointValidator()</c>; resolving it throws when none is registered).
/// Add it with <c>WithXValidationSupport()</c>.</remarks>
public sealed class ResultEndpointValidationFilter : IEndpointFilter
{
	/// <inheritdoc/>
	public ValueTask<object?> InvokeAsync(
		EndpointFilterInvocationContext context,
		EndpointFilterDelegate next)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(next);

		// Parameter binding failed (the framework set the status and runs the filters without the handler): the
		// arguments may be partly bound, so they are not validated; the result filter writes the failure.
		if (context.HttpContext.Response.StatusCode >= StatusCodes.Status400BadRequest)
		{
			return next(context);
		}

		IResultEndpointValidator validator = context
			.HttpContext
			.RequestServices
			.GetRequiredService<IResultEndpointValidator>();

		return validator.ValidateAsync(context, next);
	}
}
