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
	/// Registers the specified SQL mapper type as a singleton service in the dependency injection container.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>This method ensures that the provided SQL mapper type is registered as a singleton,
	/// meaning a single instance will be used throughout the application's lifetime. It is important that the type
	/// parameter TSqlMapper has a public constructor to be instantiated by the dependency injection
	/// framework.</remarks>
	/// <typeparam name="TSqlMapper">The type of the SQL mapper to register. Must implement the ISqlMapper interface and have a public
	/// constructor.</typeparam>
	/// <returns>The IServiceCollection instance with the SQL mapper registration added, enabling method chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataSqlMapper<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TSqlMapper>(this IServiceCollection services)
		where TSqlMapper : class, IDataSqlMapper
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddSingleton<IDataSqlMapper, TSqlMapper>();
	}

	/// <summary>
	/// Adds the SqlMapper services to the current IServiceCollection for dependency injection.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>This method requires that the IServiceCollection instance is not null. It configures
	/// the SqlMapper for use within the application, allowing database mapping functionality to be injected where
	/// needed.</remarks>
	/// <returns>The IServiceCollection instance with the SqlMapper services registered. This enables method chaining for
	/// further service configuration.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	[RequiresUnreferencedCode("The registered mapper reads the result types' constructors and properties reflectively.")]
	[RequiresDynamicCode("The registered mapper compiles property setters and constructor factories at run time.")]
	public static IServiceCollection AddXDataSqlMapper(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddXDataSqlMapper<DataSqlMapper>();
	}

	/// <summary>
	/// Registers the SQL Server implementation of the ISqlBuilder interface in the service collection.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>This method adds a singleton instance of SqlServerSqlBuilder, which provides SQL
	/// query building functionality specific to Microsoft SQL Server. The services collection must not be null when
	/// calling this method.</remarks>
	/// <returns>The IServiceCollection instance that can be used to configure additional services.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataMsSqlBuilder(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddSingleton<IDataSqlBuilder, MsDataSqlBuilder>();
	}

	/// <summary>
	/// Registers the PostgreSQL implementation of the ISqlBuilder interface in the service collection.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>This method adds a singleton instance of PostgreSqlBuilder to the service collection.
	/// Ensure that the service collection is not null before calling this method.</remarks>
	/// <returns>The IServiceCollection instance that can be used to configure additional services.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataPostgreSqlBuilder(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddSingleton<IDataSqlBuilder, PostgreDataSqlBuilder>();
	}

	/// <summary>
	/// Registers the MySQL implementation of the ISqlBuilder interface in the service collection.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>This method adds a singleton service of type ISqlBuilder with a MySqlBuilder
	/// implementation to the service collection. The method throws an ArgumentNullException if the service
	/// collection is null.</remarks>
	/// <returns>The IServiceCollection instance that can be used to configure additional services.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataMySqlBuilder(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddSingleton<IDataSqlBuilder, MyDataSqlBuilder>();
	}

	/// <summary>
	/// Registers a SQL builder implementation.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <typeparam name="TBuilder">The SQL builder type.</typeparam>
	/// <returns>The <see cref="IServiceCollection"/> instance for chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataSqlBuilder<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBuilder>(this IServiceCollection services)
		where TBuilder : class, IDataSqlBuilder
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddSingleton<IDataSqlBuilder, TBuilder>();
	}

	/// <summary>
	/// Configures <see cref="DataSqlBuilderOptions"/> and registers the SQL builder factory.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <param name="configure">An optional action to configure <see cref="DataSqlBuilderOptions"/>.</param>
	/// <remarks>
	/// <para>
	/// The configured options are also registered as a singleton <see cref="DataSqlBuilderOptions"/>,
	/// which is the single injection point consumed by every builder's
	/// <c>(DataSqlBuilderOptions?)</c> constructor — including custom builders registered through
	/// <see cref="AddXDataSqlBuilder{TBuilder}"/>. Without this call, builders resolve their
	/// parameterless constructor and use defaults.
	/// </para>
	/// <para>
	/// This also registers <see cref="IDataSqlBuilderFactory"/>, which
	/// <see cref="DataSqlServiceAccessorFactory"/> depends on.
	/// </para>
	/// </remarks>
	/// <returns>The <see cref="IServiceCollection"/> instance for chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataSqlBuilderOptions(
		this IServiceCollection services,
		Action<DataSqlBuilderOptions>? configure = null)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.Configure(configure ?? (_ => { }));
		services.TryAddEnumerable(ServiceDescriptor.Singleton<Options.IValidateOptions<DataSqlBuilderOptions>, DataSqlBuilderOptionsValidator>());
		services.TryAddSingleton(static provider =>
			provider.GetRequiredService<Options.IOptions<DataSqlBuilderOptions>>().Value);
		services.TryAddSingleton<IDataSqlBuilderFactory, DataSqlBuilderFactory>();
		return services;
	}

	/// <summary>
	/// Adds a singleton implementation of the specified factory type for SQL data service accessors to the service
	/// collection.
	/// </summary>
	/// <remarks>This method registers the specified factory type as a singleton service for
	/// IDataSqlServiceAccessorFactory. Subsequent requests for IDataSqlServiceAccessorFactory will resolve to the same
	/// instance of TFactory.</remarks>
	/// <typeparam name="TFactory">The type of the factory to register. Must implement IDataSqlServiceAccessorFactory and have a public
	/// constructor.</typeparam>
	/// <param name="services">The service collection to which the factory implementation will be added. Cannot be null.</param>
	/// <returns>The same IServiceCollection instance so that additional calls can be chained.</returns>
	public static IServiceCollection AddXDataSqlServiceAccessorFactory<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TFactory>(
		this IServiceCollection services)
		where TFactory : class, IDataSqlServiceAccessorFactory
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddSingleton<IDataSqlServiceAccessorFactory, TFactory>();
	}

	/// <summary>
	/// Adds the default implementation of the XData SQL service accessor factory to the specified service collection.
	/// </summary>
	/// <remarks>This method registers the default <see cref="DataSqlServiceAccessorFactory"/> as a singleton
	/// in the dependency injection container. Call this method during application startup to enable XData SQL service
	/// accessor support.</remarks>
	/// <param name="services">The service collection to which the XData SQL service accessor factory will be added. Cannot be null.</param>
	/// <returns>The same instance of <see cref="IServiceCollection"/> that was provided, to support method chaining.</returns>
	public static IServiceCollection AddXDataSqlServiceAccessorFactory(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddXDataSqlServiceAccessorFactory<DataSqlServiceAccessorFactory>();
	}

	/// <summary>
	/// Adds the required services for SQL data access using the specified builder and mapper types to the dependency
	/// injection container.
	/// </summary>
	/// <remarks>This method registers the specified SQL builder and mapper types as well as the
	/// IDataSqlServiceAccessor as singletons. Call this method during application startup to enable SQL data access
	/// features.</remarks>
	/// <typeparam name="TSqlBuilder">The type that implements the SQL builder logic. Must be a class implementing IDataSqlBuilder and have a public
	/// constructor.</typeparam>
	/// <typeparam name="TSqlMapper">The type that implements the SQL mapping logic. Must be a class implementing IDataSqlMapper and have a public
	/// constructor.</typeparam>
	/// <param name="services">The IServiceCollection to which the SQL data access services will be added. Cannot be null.</param>
	/// <returns>The IServiceCollection instance with the SQL data access services registered.</returns>
	public static IServiceCollection AddXDataSqlServiceAccessor<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TSqlBuilder, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TSqlMapper>(this IServiceCollection services)
		where TSqlBuilder : class, IDataSqlBuilder
		where TSqlMapper : class, IDataSqlMapper
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddXDataSqlBuilder<TSqlBuilder>();
		services.AddXDataSqlMapper<TSqlMapper>();
		return services.AddSingleton<IDataSqlServiceAccessor, DataSqlServiceAccessor>();
	}

	/// <summary>
	/// Adds the required services for SQL-based data access using the specified SQL builder to the dependency injection
	/// container.
	/// </summary>
	/// <remarks>This method registers the specified SQL builder, a SQL mapper, and a singleton accessor for
	/// SQL data services. Call this method during application startup to enable SQL data access features.</remarks>
	/// <typeparam name="TSqlBuilder">The type of the SQL builder to use for constructing SQL queries. Must implement the IDataSqlBuilder interface
	/// and have a public constructor.</typeparam>
	/// <param name="services">The service collection to which the SQL data access services will be added. Cannot be null.</param>
	/// <returns>The same IServiceCollection instance so that additional calls can be chained.</returns>
	[RequiresUnreferencedCode("The registered mapper reads the result types' constructors and properties reflectively.")]
	[RequiresDynamicCode("The registered mapper compiles property setters and constructor factories at run time.")]
	public static IServiceCollection AddXDataSqlServiceAccessor<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TSqlBuilder>(this IServiceCollection services)
		where TSqlBuilder : class, IDataSqlBuilder
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddXDataSqlBuilder<TSqlBuilder>();
		services.AddXDataSqlMapper();
		return services.AddSingleton<IDataSqlServiceAccessor, DataSqlServiceAccessor>();
	}

	/// <summary>
	/// Registers an Data SQL service accessor for the specified SQL dialect in the dependency injection container.
	/// </summary>
	/// <remarks>This method configures the dependency injection container to use the appropriate SQL builder
	/// implementation for the given SQL dialect. Supported dialects include SQL Server, PostgreSQL, MySQL, Oracle, and
	/// SQLite.</remarks>
	/// <param name="services">The service collection to which the XData SQL service accessor will be added. Cannot be null.</param>
	/// <param name="sqlDialect">The SQL dialect for which to register the service accessor. Must be a supported value of the SqlDialect
	/// enumeration.</param>
	/// <returns>The same IServiceCollection instance so that additional calls can be chained.</returns>
	/// <exception cref="ArgumentException">Thrown if the specified sqlDialect is not supported.</exception>
	[RequiresUnreferencedCode("The registered mapper reads the result types' constructors and properties reflectively.")]
	[RequiresDynamicCode("The registered mapper compiles property setters and constructor factories at run time.")]
	public static IServiceCollection AddXDataSqlServiceAccessorFor(this IServiceCollection services, SqlDialect sqlDialect)
	{
		ArgumentNullException.ThrowIfNull(services);

		switch (sqlDialect)
		{
			case SqlDialect.SqlServer:
				services.AddXDataSqlServiceAccessor<MsDataSqlBuilder>();
				break;
			case SqlDialect.PostgreSql:
				services.AddXDataSqlServiceAccessor<PostgreDataSqlBuilder>();
				break;
			case SqlDialect.MySql:
				services.AddXDataSqlServiceAccessor<MyDataSqlBuilder>();
				break;
			case SqlDialect.Oracle:
				services.AddXDataSqlServiceAccessor<OracleDataSqlBuilder>();
				break;
			case SqlDialect.SQLite:
				services.AddXDataSqlServiceAccessor<LiteDataSqlBuilder>();
				break;
			default:
				throw new ArgumentException($"Unsupported SQL dialect: {sqlDialect}", nameof(sqlDialect));
		}

		return services;
	}
}
