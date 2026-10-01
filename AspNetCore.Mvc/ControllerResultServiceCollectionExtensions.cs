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
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Registers the MVC integration of Xpandables results (Xpandables.AspNetCore.Mvc).
/// </summary>
public static class ControllerResultServiceCollectionExtensions
{
	/// <summary>
	/// Adds Result MVC options configuration for Controller to the service collection.
	/// </summary>
	/// <remarks>Call this method during application startup to enable custom MVC options for
	/// XController. This method registers the necessary configuration as a singleton service.</remarks>
	/// <returns>The service collection with Controller MVC options configured. The same instance as the input is returned
	/// for chaining.</returns>
	public static IServiceCollection AddXControllerResultMvcOptions(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddSingleton<IConfigureOptions<MvcOptions>, ControllerResultMvcOptions>();

		return services;
	}

}
