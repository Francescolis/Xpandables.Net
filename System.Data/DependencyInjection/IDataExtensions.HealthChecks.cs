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
using System.Data;

using Microsoft.Extensions.Diagnostics.HealthChecks;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

public static partial class IDataExtensions
{
	/// <summary>
	/// Adds a health check that opens a connection of a database registered with <c>AddXData</c> and runs its dialect's
	/// ping (<c>SELECT 1</c>; Oracle <c>SELECT 1 FROM DUAL</c>): healthy when it answers, otherwise
	/// <paramref name="failureStatus"/> with the exception.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <param name="name">The health check's name. Defaults to <c>data</c>.</param>
	/// <param name="databaseKey">The key of the database (<c>AddXData(key, …)</c>), or <see langword="null"/> for the default one.</param>
	/// <param name="failureStatus">The status reported on failure. Defaults to <see cref="HealthStatus.Unhealthy"/>.</param>
	/// <param name="timeout">The time the check may take before it is reported as failed, or <see langword="null"/> for the health check service's default.</param>
	/// <param name="tags">Tags filtering which checks an endpoint runs.</param>
	/// <returns>The service collection.</returns>
	public static IServiceCollection AddXDataHealthCheck(
		this IServiceCollection services,
		string name = "data",
		string? databaseKey = null,
		HealthStatus? failureStatus = null,
		TimeSpan? timeout = null,
		params IEnumerable<string> tags)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentException.ThrowIfNullOrWhiteSpace(name);

		_ = services.AddHealthChecks().Add(new HealthCheckRegistration(
			name,
			provider => new DataHealthCheck(provider, databaseKey),
			failureStatus,
			tags,
			timeout));
		return services;
	}
}
