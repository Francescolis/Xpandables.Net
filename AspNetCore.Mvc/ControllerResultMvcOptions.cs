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
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Mvc;

/// <summary>
/// Plugs the Xpandables result filters into MVC, and makes <c>[ApiController]</c>'s invalid-model response a
/// <see cref="System.Results.Result"/> like every other failure.
/// </summary>
/// <remarks>It adds <see cref="ControllerResultFilter"/> and sets <see cref="ApiBehaviorOptions.InvalidModelStateResponseFactory"/>;
/// <see cref="ControllerResultFilter"/> turns every failure into the same problem details. It changes nothing else:
/// endpoint routing and content negotiation stay the application's, and
/// <see cref="ControllerResultValidationFilterAttribute"/> is applied by the application where it wants it (a view
/// controller re-renders its form instead).</remarks>
public sealed class ControllerResultMvcOptions : IConfigureOptions<MvcOptions>, IConfigureOptions<ApiBehaviorOptions>
{
	/// <inheritdoc/>
	public void Configure(MvcOptions options)
	{
		ArgumentNullException.ThrowIfNull(options);

		_ = options.Filters.Add<ControllerResultFilter>(int.MinValue);
	}

	/// <inheritdoc/>
	/// <remarks><c>[ApiController]</c>'s invalid-model filter runs before the other action filters and answers with this
	/// factory: the model state as a <see cref="System.Results.Result"/>, so the same problem details as every other
	/// failure. <c>ControllerBase.ValidationProblem()</c> and its overloads do not use this factory: they build MVC's own
	/// <see cref="ValidationProblemDetails"/> with the registered <c>ProblemDetailsFactory</c>. Set the factory after
	/// <c>AddXControllerResultMvcOptions()</c> to keep MVC's own response.</remarks>
	public void Configure(ApiBehaviorOptions options)
	{
		ArgumentNullException.ThrowIfNull(options);

		options.InvalidModelStateResponseFactory = static context => context.ModelState.ToBadRequestResult(context.HttpContext);
	}
}
