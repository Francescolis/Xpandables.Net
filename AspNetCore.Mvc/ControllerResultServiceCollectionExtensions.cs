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
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Registers the MVC integration of Xpandables results (Xpandables.AspNetCore.Mvc).
/// </summary>
public static class ControllerResultServiceCollectionExtensions
{
	/// <summary>
	/// Adds the MVC integration of Xpandables results: the result filters and <c>[ApiController]</c>'s invalid-model
	/// response (see <see cref="ControllerResultMvcOptions"/>).
	/// </summary>
	/// <remarks>Calling it again adds nothing more. It adds MVC's core services first, so MVC's own options setup runs
	/// before this one whether <c>AddControllers()</c> is called before or after. Apply
	/// <see cref="Microsoft.AspNetCore.Mvc.Filters.ControllerResultValidationFilterAttribute"/> to the controllers or
	/// actions that should answer an invalid model with a failure result.</remarks>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection, for chaining.</returns>
	public static IServiceCollection AddXControllerResultMvcOptions(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		// MVC's ApiBehaviorOptionsSetup sets InvalidModelStateResponseFactory too: registered first, it runs first.
		services.AddMvcCore();
		services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<MvcOptions>, ControllerResultMvcOptions>());
		services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<ApiBehaviorOptions>, ControllerResultMvcOptions>());
		return services;
	}
}
