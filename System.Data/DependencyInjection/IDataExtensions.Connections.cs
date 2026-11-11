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

public static partial class IDataExtensions
{
	/// <summary>
	/// Registers the database connection factory and scope factory providers in the service collection.
	/// The connection strings come from <c>IConfiguration</c> and name their provider with <c>Provider=</c>:
	/// <code language="csharp">
	/// public sealed class ReportingReader(IDataConnectionScopeFactoryProvider provider)
	/// {
	///     public async Task&lt;object?&gt; ReadAsync(CancellationToken cancellationToken)
	///     {
	///         await using IDataConnectionScope scope = provider.CreateScope("Reporting");
	///         await scope.EnsureOpenAsync(cancellationToken);
	///         await using DbCommand command = scope.CreateCommand();
	///         command.CommandText = "SELECT COUNT(*) FROM Sales";
	///         return await command.ExecuteScalarAsync(cancellationToken);
	///     }
	/// }
	/// </code>
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>This method is typically used in the startup configuration of an application to set
	/// up database connection management services.</remarks>
	/// <returns>The updated IServiceCollection instance, allowing for method chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataConnectionFactoryProviders(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddXDataConnectionFactoryProvider();
		services.AddXDataConnectionScopeFactoryProvider();

		return services;
	}

	/// <summary>
	/// Adds a database connection factory provider to the service collection for dependency injection.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>Call this method during application startup to register the
	/// DataConnectionFactoryProvider implementation. This allows application components to resolve and use
	/// database connection factories via dependency injection.</remarks>
	/// <returns>The service collection instance with the database connection factory provider registered. This enables
	/// further configuration of additional services.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataConnectionFactoryProvider(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddXDataConnectionFactoryProvider<DataConnectionFactoryProvider>();
	}

	/// <summary>
	/// Adds a provider for managing database connection scopes using the Data framework.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>This method is intended to be called during the service configuration phase,
	/// typically in the Startup class. It registers the DataConnectionScopeFactoryProvider as the implementation
	/// for managing database connection scopes.</remarks>
	/// <returns>An instance of IServiceCollection that can be used to configure additional services.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataConnectionScopeFactoryProvider(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddXDataConnectionScopeFactoryProvider<DataConnectionScopeFactoryProvider>();
	}

	/// <summary>
	/// Registers the specified implementation of IDataConnectionFactoryProvider as a singleton service in the
	/// dependency injection container.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>Use this method to make a custom IDataConnectionFactoryProvider implementation
	/// available for dependency injection throughout the application. The provider will be registered as a
	/// singleton, ensuring a single shared instance is used.</remarks>
	/// <typeparam name="TProvider">The type of the connection factory provider to register. Must be a class that implements
	/// IDataConnectionFactoryProvider and has a public constructor.</typeparam>
	/// <returns>The IServiceCollection instance with the provider registered, to support method chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataConnectionFactoryProvider
		<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>(this IServiceCollection services)
		where TProvider : class, IDataConnectionFactoryProvider
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<IDataConnectionFactoryProvider, TProvider>();
		return services;
	}

	/// <summary>
	/// Registers a singleton implementation of the specified database connection scope factory provider with the
	/// service collection.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>This method is intended for use when configuring dependency injection for database
	/// connection scope management. It throws an ArgumentNullException if the service collection is null. The scopes it
	/// creates log their transactions through the container's <see cref="ILoggerFactory"/> unless their options name one.</remarks>
	/// <typeparam name="TProvider">The type of the database connection scope factory provider to register. Must be a class that implements
	/// IDataConnectionScopeFactoryProvider and has a public constructor.</typeparam>
	/// <returns>The IServiceCollection instance, to allow for method chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataConnectionScopeFactoryProvider
		<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>(this IServiceCollection services)
		where TProvider : class, IDataConnectionScopeFactoryProvider
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<IDataConnectionScopeFactoryProvider, TProvider>();

		// The scopes of every name, configured through UseConnectionStringName or not, log their transactions through the
		// container's logger factory and wait their retries on its TimeProvider. Registered once, however many calls.
		services.AddOptions();
		services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<DataConnectionScopeOptions>, ScopeOptionsPostConfigure>());
		return services;
	}

	/// <summary>Gives the scope options of every connection name the container's logger factory and clock.</summary>
	[SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "Created by the container.")]
	private sealed class ScopeOptionsPostConfigure(IServiceProvider provider) : IPostConfigureOptions<DataConnectionScopeOptions>
	{
		public void PostConfigure(string? name, DataConnectionScopeOptions options)
		{
			ArgumentNullException.ThrowIfNull(options);
			options.LoggerFactory ??= provider.GetService<ILoggerFactory>();
			options.TimeProvider = provider.GetService<TimeProvider>() ?? options.TimeProvider;
		}
	}

	/// <summary>
	/// Registers a SQL Server database connection factory with the specified connection string in the service
	/// collection.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>This method adds a singleton implementation of <see cref="IDataConnectionFactory"/> configured for
	/// SQL Server to the service collection, unless one is already registered. Ensure that the provided connection string
	/// is valid to avoid runtime errors when creating database connections.</remarks>
	/// <param name="connectionString">The connection string used to establish connections to the SQL Server database. This value must not be null,
	/// empty, or consist only of white-space characters.</param>
	/// <returns>The updated IServiceCollection instance, enabling method chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	/// <exception cref="ArgumentException">Thrown when <paramref name="connectionString"/> is null or whitespace.</exception>
	public static IServiceCollection AddXDataConnectionMsSqlServer(this IServiceCollection services, string connectionString)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
		return services.ReplaceService(ServiceDescriptor.Singleton<IDataConnectionFactory>(
			_ => new DataConnectionFactory(DbProviders.MsSqlServer.InvariantName, connectionString)));
	}

	/// <summary>
	/// Registers a PostgreSQL database connection factory with the specified connection string for dependency
	/// injection.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>Throws an ArgumentNullException if the services collection is null, or an
	/// ArgumentException if the connection string is null or consists only of white-space characters. Use this
	/// method during application startup to configure PostgreSQL database connectivity for services that depend on
	/// <see cref="IDataConnectionFactory"/>; an earlier registration of it is kept.</remarks>
	/// <param name="connectionString">The connection string used to establish connections to the PostgreSQL database. This value cannot be null or
	/// whitespace.</param>
	/// <returns>The updated IServiceCollection instance, enabling method chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	/// <exception cref="ArgumentException">Thrown when <paramref name="connectionString"/> is null or whitespace.</exception>
	public static IServiceCollection AddXDataConnectionPostgreSql(this IServiceCollection services, string connectionString)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
		return services.ReplaceService(ServiceDescriptor.Singleton<IDataConnectionFactory>(
			_ => new DataConnectionFactory(DbProviders.PostgreSql.InvariantName, connectionString)));
	}

	/// <summary>
	/// Registers a MySQL database connection factory with the specified connection string for dependency injection.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>This method throws an <see cref="ArgumentNullException"/> if the service collection
	/// is null, and an <see cref="ArgumentException"/> if the connection string is null or consists only of
	/// white-space characters. Use this method to configure MySQL database connectivity in applications that
	/// utilize dependency injection.</remarks>
	/// <param name="connectionString">The connection string used to establish connections to the MySQL database. This value cannot be null or
	/// whitespace.</param>
	/// <returns>The updated <see cref="IServiceCollection"/> instance, enabling method chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	/// <exception cref="ArgumentException">Thrown when <paramref name="connectionString"/> is null or whitespace.</exception>
	public static IServiceCollection AddXDataConnectionMySql(this IServiceCollection services, string connectionString)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
		return services.ReplaceService(ServiceDescriptor.Singleton<IDataConnectionFactory>(
			_ => new DataConnectionFactory(DbProviders.MySql.InvariantName, connectionString)));
	}

	/// <summary>
	/// Registers an Oracle database connection factory with the specified connection string for dependency injection.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <param name="connectionString">The connection string used to establish connections to the Oracle database. This value cannot be null or whitespace.</param>
	/// <returns>The updated IServiceCollection instance, enabling method chaining.</returns>
	public static IServiceCollection AddXDataConnectionOracle(this IServiceCollection services, string connectionString)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
		return services.ReplaceService(ServiceDescriptor.Singleton<IDataConnectionFactory>(
			_ => new DataConnectionFactory(DbProviders.Oracle.InvariantName, connectionString)));
	}

	/// <summary>
	/// Registers a SQLite database connection factory with the specified connection string for dependency injection.
	/// </summary>
	/// <remarks>This method throws an <see cref="ArgumentNullException"/> if the service collection
	/// is null, and an <see cref="ArgumentException"/> if the connection string is null or consists only of
	/// white-space characters. Use this method to configure SQLite database connectivity in applications that
	/// utilize dependency injection.</remarks>
	/// <param name="services">The <see cref="IServiceCollection"/> to add the services to.</param>
	/// <param name="connectionString">The connection string used to establish connections to the SQLite database. This value cannot be null or
	/// whitespace.</param>
	/// <returns>The updated <see cref="IServiceCollection"/> instance, enabling method chaining.</returns>
	public static IServiceCollection AddXDataConnectionSQLite(this IServiceCollection services, string connectionString)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
		return services.ReplaceService(ServiceDescriptor.Singleton<IDataConnectionFactory>(
			_ => new DataConnectionFactory(DbProviders.SQLite.InvariantName, connectionString)));
	}

	/// <summary>
	/// Registers a default database connection factory using provider invariant name and connection string.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <param name="providerInvariantName">The provider invariant name.</param>
	/// <param name="connectionString">The connection string.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance for chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	/// <exception cref="ArgumentException">Thrown when <paramref name="providerInvariantName"/> or <paramref name="connectionString"/> is null or whitespace.</exception>
	public static IServiceCollection AddXDataConnectionFactory(this IServiceCollection services, string providerInvariantName, string connectionString)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentException.ThrowIfNullOrWhiteSpace(providerInvariantName);
		ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

		return services.ReplaceService(ServiceDescriptor.Singleton<IDataConnectionFactory>(
			_ => new DataConnectionFactory(providerInvariantName, connectionString)));
	}

	/// <summary>
	/// Registers a custom database connection factory implementation.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <typeparam name="TFactory">The connection factory type.</typeparam>
	/// <returns>The <see cref="IServiceCollection"/> instance for chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataConnectionFactory<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TFactory>(this IServiceCollection services)
		where TFactory : class, IDataConnectionFactory
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.ReplaceService(ServiceDescriptor.Singleton<IDataConnectionFactory, TFactory>());
	}

	/// <summary>
	/// Registers the default connection scope factory.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance for chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataConnectionScopeFactory(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<IDataConnectionScopeFactory, DataConnectionScopeFactory>();
		return services;
	}

	/// <summary>
	/// Adds a scoped database connection provider to the service collection, enabling dependency injection of
	/// database connection scopes for data operations.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>This method requires that the service collection has been initialized and that an
	/// implementation of IDataConnectionScopeFactory is registered. It configures the service collection to
	/// provide a scoped database connection for each request or operation scope.</remarks>
	/// <returns>The same IServiceCollection instance so that additional calls can be chained.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataConnectionScope(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddScoped(static sp => sp.GetRequiredService<IDataConnectionScopeFactory>().CreateScope());
		return services;
	}

	/// <summary>
	/// Registers a factory for creating instances of IDataConnectionScope with a scoped service lifetime.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>A new instance of IDataConnectionScope is created for each scope, which is
	/// typically per web request in ASP.NET Core applications. This approach is recommended for managing database
	/// connections in a scoped manner.</remarks>
	/// <param name="factory">A factory function that creates an instance of IDataConnectionScope. This parameter cannot be null.</param>
	/// <returns>The IServiceCollection instance to allow for method chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> or <paramref name="factory"/> is null.</exception>
	public static IServiceCollection AddXDataConnectionScope(this IServiceCollection services, Func<IServiceProvider, IDataConnectionScope> factory)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(factory);
		return services.ReplaceService(ServiceDescriptor.Scoped(factory));
	}

	/// <summary>
	/// The database a flat keyed registration targets: the database registered with <c>AddXData(key, …)</c> when one
	/// exists under that key, otherwise the default database.
	/// </summary>
	internal static object? DatabaseKeyOf(IServiceProvider provider, object? key) =>
		key is not null && provider.GetService<IServiceProviderIsKeyedService>()?.IsKeyedService(typeof(IDataConnectionScope), key) == true
			? key
			: null;

	/// <summary>Resolves a service of a database (keyed when <paramref name="databaseKey"/> is not null).</summary>
	internal static T DatabaseService<T>(IServiceProvider provider, object? databaseKey)
		where T : notnull =>
		databaseKey is null ? provider.GetRequiredService<T>() : provider.GetRequiredKeyedService<T>(databaseKey);

	/// <summary>Resolves an optional service of a database (keyed when <paramref name="databaseKey"/> is not null).</summary>
	internal static T? OptionalDatabaseService<T>(IServiceProvider provider, object? databaseKey)
		where T : class =>
		databaseKey is null ? provider.GetService<T>() : provider.GetKeyedService<T>(databaseKey);
}
