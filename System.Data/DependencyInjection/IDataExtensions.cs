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
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides extension methods for registering data unit of work and repository services with an IServiceCollection for
/// dependency injection.
/// </summary>
/// <remarks>The methods in this class enable flexible registration of IDataUnitOfWork and IDataRepository
/// implementations, supporting both keyed and non-keyed registrations, as well as configurable service lifetimes. These
/// extensions help ensure that data access patterns are consistently and correctly integrated into the application's
/// dependency injection container. Type constraints and runtime checks are used to enforce that only valid
/// implementations are registered. Some methods support automatic discovery and registration of repository types from
/// assemblies.</remarks>
public static partial class IDataExtensions
{
	/// <summary>
	/// Registers the default database: its connections, a scoped connection scope shared by its unit of work and
	/// repositories, the SQL service accessor for its dialect, the repositories added, the interceptor chain and
	/// telemetry.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <param name="configure">Configures the database; exactly one <c>Use…</c> call is required.</param>
	/// <returns>The service collection.</returns>
	/// <exception cref="InvalidOperationException">The builder has no <c>Use…</c> call, or more than one.</exception>
	[RequiresUnreferencedCode("The registered mapper, repositories and unit of work map rows to entities reflectively.")]
	[RequiresDynamicCode("The registered mapper, repositories and unit of work compile code at run time.")]
	public static IServiceCollection AddXData(this IServiceCollection services, Action<DataBuilder> configure) =>
		AddDatabase(services, key: null, configure);

	/// <summary>
	/// Registers a database under <paramref name="key"/>: every service is keyed, so its unit of work, repositories and
	/// interceptors never see another database's connection scope. Resolve them with <c>[FromKeyedServices(key)]</c> or
	/// <c>GetRequiredKeyedService</c>.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <param name="key">The database key.</param>
	/// <param name="configure">Configures the database; exactly one <c>Use…</c> call is required.</param>
	/// <returns>The service collection.</returns>
	/// <exception cref="InvalidOperationException">The builder has no <c>Use…</c> call, or more than one.</exception>
	[RequiresUnreferencedCode("The registered mapper, repositories and unit of work map rows to entities reflectively.")]
	[RequiresDynamicCode("The registered mapper, repositories and unit of work compile code at run time.")]
	public static IServiceCollection AddXData(this IServiceCollection services, string key, Action<DataBuilder> configure)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(key);
		return AddDatabase(services, key, configure);
	}

	private static IServiceCollection AddDatabase(IServiceCollection services, string? key, Action<DataBuilder> configure)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(configure);

		var builder = new DataBuilder(key);
		configure(builder);
		builder.Apply(services);
		return services;
	}
}
