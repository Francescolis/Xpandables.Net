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
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Registers the services of paged endpoints.
/// </summary>
public static class AsyncPagedServiceCollectionExtensions
{
	/// <summary>
	/// Registers an <see cref="ICursorTokenProtector"/> over ASP.NET Core Data Protection, which signs and verifies the
	/// continuation tokens of the application, and the <see cref="PaginationLimits"/> options
	/// (<c>IOptions&lt;PaginationLimits&gt;</c>).
	/// </summary>
	/// <remarks>A protector the application registered before this call is kept. A handler passes both to
	/// <see cref="Pagination.FromRequest"/> and the protector to <see cref="PaginationOptions.Protector"/>. The limits are
	/// validated when the host starts (and when first read): both sizes positive and the default no larger than the
	/// maximum, otherwise an <see cref="OptionsValidationException"/>.</remarks>
	/// <param name="services">The service collection.</param>
	/// <param name="configureLimits">Configures the limits; the defaults are a maximum of 1000 and a default of 50.</param>
	/// <returns>The service collection.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXAsyncPaged(this IServiceCollection services, Action<PaginationLimits>? configureLimits = null)
	{
		ArgumentNullException.ThrowIfNull(services);

		_ = services.AddDataProtection();
		services.TryAddSingleton<ICursorTokenProtector, DataProtectionCursorTokenProtector>();

		OptionsBuilder<PaginationLimits> limits = services.AddOptions<PaginationLimits>();
		if (configureLimits is not null)
		{
			_ = limits.Configure(configureLimits);
		}

		// Limits Pagination.FromRequest would refuse on every request fail once, when the host starts.
		_ = limits
			.Validate(
				static l => l.MaxPageSize >= 1 && l.DefaultPageSize >= 1 && l.DefaultPageSize <= l.MaxPageSize,
				"PaginationLimits: MaxPageSize and DefaultPageSize must be positive, and DefaultPageSize no larger than MaxPageSize.")
			.ValidateOnStart();

		return services;
	}
}
