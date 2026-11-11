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
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

using Microsoft.Extensions.DependencyInjection.Extensions;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Configures one database for <see cref="IDataExtensions.AddXData(IServiceCollection, Action{DataBuilder})"/>: where
/// its connections come from (exactly one <c>Use…</c> call), its SQL builder options, its commands, repositories,
/// interceptors and telemetry.
/// </summary>
/// <remarks>
/// <para>Per database, <c>AddXData</c> registers the connection factory, the scope factory, a scoped
/// <see cref="IDataConnectionScope"/> (one connection per DI scope), the SQL service accessor — its SQL builder follows
/// the dialect of the connection factory — a scoped <see cref="IDataUnitOfWork"/> over that scope, the repositories
/// added, and the interceptor chain. A keyed database registers all of them under its key: its unit of work,
/// repositories and interceptors never see another database's scope.</para>
/// </remarks>
public sealed class DataBuilder
{
	private readonly List<Action<IServiceCollection>> _registrations = [];
	private readonly DataSqlBuilderOptions _sqlBuilderOptions = new();
	private readonly DataTelemetryOptions _telemetry = new();
	private Func<IServiceProvider, IDataConnectionFactory>? _connectionFactory;
	private SqlDialectDefinition? _sqlDialect;
	private readonly DataConnectionScopeOptions _scopeOptions = new();
	private string? _connectionName;
	private bool _readsConfiguration;
	private bool _validateOnStart = true;

	internal DataBuilder(object? key) => Key = key;

	/// <summary>Gets the key of the database, or <see langword="null"/> for the default one.</summary>
	internal object? Key { get; }

	/// <summary>
	/// Takes connections from a data source you built (for example an <c>NpgsqlDataSource</c>). The data source is not
	/// disposed by the library.
	/// </summary>
	/// <param name="dataSource">The data source.</param>
	/// <param name="dialect">The SQL dialect of its provider.</param>
	/// <returns>The builder.</returns>
	public DataBuilder UseDataSource(DbDataSource dataSource, SqlDialect dialect)
	{
		ArgumentNullException.ThrowIfNull(dataSource);
		return Use(_ => new DataConnectionFactory(dataSource, dialect));
	}

	/// <summary>Connects to SQL Server (<c>Microsoft.Data.SqlClient</c>, registered in <c>DbProviderFactories</c>).</summary>
	/// <param name="connectionString">The connection string.</param>
	/// <returns>The builder.</returns>
	public DataBuilder UseSqlServer(string connectionString) => UseProvider(DbProviders.MsSqlServer.InvariantName, connectionString);

	/// <summary>Connects to PostgreSQL (<c>Npgsql</c>, registered in <c>DbProviderFactories</c>).</summary>
	/// <param name="connectionString">The connection string.</param>
	/// <returns>The builder.</returns>
	public DataBuilder UsePostgreSql(string connectionString) => UseProvider(DbProviders.PostgreSql.InvariantName, connectionString);

	/// <summary>Connects to MySQL (<c>MySqlConnector</c>, registered in <c>DbProviderFactories</c>).</summary>
	/// <param name="connectionString">The connection string.</param>
	/// <returns>The builder.</returns>
	public DataBuilder UseMySql(string connectionString) => UseProvider(DbProviders.MySql.InvariantName, connectionString);

	/// <summary>Connects to Oracle (<c>Oracle.ManagedDataAccess.Client</c>, registered in <c>DbProviderFactories</c>).</summary>
	/// <param name="connectionString">The connection string.</param>
	/// <returns>The builder.</returns>
	public DataBuilder UseOracle(string connectionString) => UseProvider(DbProviders.Oracle.InvariantName, connectionString);

	/// <summary>Connects to SQLite (<c>Microsoft.Data.Sqlite</c>, registered in <c>DbProviderFactories</c>).</summary>
	/// <param name="connectionString">The connection string.</param>
	/// <returns>The builder.</returns>
	public DataBuilder UseSqlite(string connectionString) => UseProvider(DbProviders.SQLite.InvariantName, connectionString);

	/// <summary>
	/// Writes this database's SQL with <paramref name="definition"/> — a built-in dialect adjusted by a subclass
	/// (<see cref="SqlServerDialect"/>, <see cref="PostgreSqlDialect"/>, …) or a dialect of your own — instead of the
	/// built-in one of the connection's dialect. The options of <see cref="ConfigureSqlBuilder"/> apply to it.
	/// </summary>
	/// <param name="definition">The dialect definition; its <see cref="SqlDialectDefinition.Dialect"/> must be the
	/// connection's.</param>
	/// <returns>The builder.</returns>
	public DataBuilder UseSqlDialect(SqlDialectDefinition definition)
	{
		ArgumentNullException.ThrowIfNull(definition);
		_sqlDialect = definition;
		return this;
	}

	/// <summary>
	/// Reads the connection string <paramref name="name"/> from <c>IConfiguration</c>; it names its provider with
	/// <c>Provider=</c>, which also gives the dialect.
	/// </summary>
	/// <param name="name">The connection string name.</param>
	/// <returns>The builder.</returns>
	/// <remarks>One connection string name has one set of scope options: two databases that use the same name configure the
	/// same options, and the last one registered wins.</remarks>
	public DataBuilder UseConnectionStringName(string name)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(name);
		_readsConfiguration = true;
		_connectionName = name;
		return Use(provider => provider.GetRequiredService<IDataConnectionFactoryProvider>().GetFactory(name));
	}

	/// <summary>Configures the SQL builder of this database.</summary>
	/// <param name="configure">Sets the options.</param>
	/// <returns>The builder.</returns>
	public DataBuilder ConfigureSqlBuilder(Action<DataSqlBuilderOptions> configure)
	{
		ArgumentNullException.ThrowIfNull(configure);
		configure(_sqlBuilderOptions);
		return this;
	}

	/// <summary>Configures the traces and metrics of this database's commands.</summary>
	/// <param name="configure">Sets the options.</param>
	/// <returns>The builder.</returns>
	public DataBuilder ConfigureTelemetry(Action<DataTelemetryOptions> configure)
	{
		ArgumentNullException.ThrowIfNull(configure);
		configure(_telemetry);
		return this;
	}

	/// <summary>
	/// Configures every <see cref="DbCommand"/> of this database once its transaction is set, for a provider setting the
	/// library does not write: the SQL the repositories build, raw text, procedures, the commands of
	/// <see cref="IDataConnectionScope.CreateCommand()"/>, and the one that sends waiting savepoint statements.
	/// </summary>
	/// <param name="configure">Configures a command; cast it to the provider's type.</param>
	/// <returns>The builder.</returns>
	/// <remarks>
	/// <para>A second call adds its action after the first: both run, in the order given.</para>
	/// <para>ODP.NET binds a procedure's parameters by position unless <c>OracleCommand.BindByName</c> is set:
	/// <c>.UseOracle(connectionString).ConfigureCommands(static command =&gt; ((OracleCommand)command).BindByName = true)</c>
	/// binds them by name. The SQL the library writes names each parameter once, in order: it needs neither.</para>
	/// <para>An exception the action throws reaches the caller of the operation, and the command is disposed. A
	/// <see cref="DbBatch"/> (the queries of <c>QueryAsync(queries)</c> where the provider batches them; not on ODP.NET)
	/// holds <see cref="DbBatchCommand"/>s, which are not commands: it is not configured.</para>
	/// </remarks>
	public DataBuilder ConfigureCommands(Action<DbCommand> configure)
	{
		ArgumentNullException.ThrowIfNull(configure);
		_scopeOptions.ConfigureCommand += configure;
		return this;
	}

	/// <summary>
	/// Sets the timeout of every command and every batch of this database - the repositories' SQL, raw text, procedures, the
	/// commands of <see cref="IDataConnectionScope.CreateCommand()"/>, and the scopes <see cref="IDataConnectionScopeFactoryProvider"/>
	/// creates for its named connection. Rounded up to whole seconds; <see cref="TimeSpan.Zero"/> waits without limit.
	/// </summary>
	/// <param name="timeout">The timeout.</param>
	/// <returns>The builder.</returns>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is negative.</exception>
	public DataBuilder CommandTimeout(TimeSpan timeout)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(timeout, TimeSpan.Zero);
		_scopeOptions.CommandTimeout = timeout;
		return this;
	}

	/// <summary>
	/// Sets when this database's scopes give their connection back to the pool: after each command outside a transaction
	/// (<see cref="DataConnectionRelease.AfterCommand"/>, the default) or when the scope is disposed
	/// (<see cref="DataConnectionRelease.OnDispose"/>, for session state such as temporary tables).
	/// </summary>
	/// <param name="release">When the connection is released.</param>
	/// <returns>The builder.</returns>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="release"/> is not a <see cref="DataConnectionRelease"/> member.</exception>
	public DataBuilder ConnectionRelease(DataConnectionRelease release)
	{
		_scopeOptions.ConnectionRelease = release;
		return this;
	}

	/// <summary>
	/// Configures how this database retries a transient failure (<see cref="SqlDialectDefinition.IsTransient"/>): a command
	/// run outside a transaction, and the work of <see cref="IDataUnitOfWork.ExecuteInTransactionAsync"/>. On by default:
	/// 3 retries, from 100 ms, doubling, with jitter.
	/// </summary>
	/// <param name="configure">Sets the options.</param>
	/// <returns>The builder.</returns>
	public DataBuilder ConfigureRetry(Action<DataRetryOptions> configure)
	{
		ArgumentNullException.ThrowIfNull(configure);
		configure(_scopeOptions.Retry);
		return this;
	}

	/// <summary>Registers a scoped <see cref="IDataRepository{TData}"/> over this database's scope.</summary>
	/// <typeparam name="TData">The entity type.</typeparam>
	/// <returns>The builder.</returns>
	public DataBuilder AddRepository<TData>()
		where TData : class
	{
		object? key = Key;
		_registrations.Add(services => Add(services, key, typeof(IDataRepository<TData>), ServiceLifetime.Scoped, provider =>
			new DataRepository<TData>(
				Required<IDataConnectionScope>(provider, key),
				Required<IDataSqlServiceAccessor>(provider, key),
				Optional<IDataCommandInterceptor>(provider, key))));
		return this;
	}

	/// <summary>
	/// Registers a scoped custom repository: its constructor receives this database's scope, SQL service accessor and
	/// interceptor chain, other parameters coming from the container.
	/// </summary>
	/// <typeparam name="TService">The repository service type.</typeparam>
	/// <typeparam name="TImplementation">The repository implementation.</typeparam>
	/// <returns>The builder.</returns>
	public DataBuilder AddRepository<TService, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>()
		where TService : class, IDataRepository
		where TImplementation : class, TService
	{
		object? key = Key;
		Func<IServiceProvider, object?, TImplementation> activate = IDataExtensions.DatabaseActivator<TImplementation>();
		_registrations.Add(services => Add(services, key, typeof(TService), ServiceLifetime.Scoped, provider => activate(provider, key)));
		return this;
	}

	/// <summary>Adds an interceptor to this database's chain (once per type).</summary>
	/// <typeparam name="TInterceptor">The interceptor type.</typeparam>
	/// <param name="lifetime">The interceptor's lifetime: a chain with a scoped or transient member is built per scope.</param>
	/// <returns>The builder.</returns>
	public DataBuilder AddInterceptor<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TInterceptor>(
		ServiceLifetime lifetime = ServiceLifetime.Singleton)
		where TInterceptor : class, IDataCommandInterceptor
	{
		object? key = Key;
		_registrations.Add(services => services.TryAddEnumerable(new ServiceDescriptor(
			typeof(IDataCommandInterceptor), new IDataExtensions.DataInterceptorKey(key), typeof(TInterceptor), lifetime)));
		return this;
	}

	/// <summary>Adds the logging interceptor (<see cref="DataLoggingCommandInterceptor"/>) to this database's chain.</summary>
	/// <param name="configure">Sets the logging options, shared by every database.</param>
	/// <returns>The builder.</returns>
	public DataBuilder AddLogging(Action<DataCommandInterceptorOptions>? configure = null)
	{
		_registrations.Add(services => services.Configure(configure ?? (_ => { })));
		return AddInterceptor<DataLoggingCommandInterceptor>();
	}

	/// <summary>
	/// Sets whether the host checks this database when it starts (on by default): the connection factory is built and a
	/// connection created — not opened — so an unregistered provider or a connection string the provider rejects stops the
	/// application at startup instead of failing its first request. The generic host runs the check
	/// (<see cref="Microsoft.Extensions.Options.IStartupValidator"/>); a service provider built without the host never runs
	/// it, unless you call <c>IStartupValidator.Validate()</c>.
	/// </summary>
	/// <param name="enabled">Whether the check runs.</param>
	/// <returns>The builder.</returns>
	public DataBuilder ValidateOnStart(bool enabled = true)
	{
		_validateOnStart = enabled;
		return this;
	}

	/// <summary>Registers the database's services; called by <c>AddXData</c> once the builder is configured.</summary>
	internal void Apply(IServiceCollection services)
	{
		Func<IServiceProvider, IDataConnectionFactory> connectionFactory = _connectionFactory ?? throw new InvalidOperationException(
			"A database needs one Use… call (UseDataSource, UseSqlServer, UsePostgreSql, UseMySql, UseOracle, UseSqlite or UseConnectionStringName).");
		if (DataSqlBuilderOptions.Validate(_sqlBuilderOptions) is { } invalid)
		{
			throw new InvalidOperationException(invalid);
		}

		object? key = Key;

		// A second AddXData of a database would replace its services silently: its repositories would then work on the
		// second one.
		if (services.Any(descriptor => descriptor.ServiceType == typeof(DatabaseRegistered) && Equals(descriptor.ServiceKey, key)))
		{
			throw new InvalidOperationException(key is null
				? "The default database is registered already: AddXData configures it once."
				: $"The database '{key}' is registered already: AddXData configures it once.");
		}

		services.Add(key is null
			? ServiceDescriptor.Singleton(new DatabaseRegistered())
			: ServiceDescriptor.KeyedSingleton(key, new DatabaseRegistered()));

		DataSqlBuilderOptions sqlBuilderOptions = _sqlBuilderOptions;
		SqlDialectDefinition? sqlDialect = _sqlDialect;
		DataConnectionScopeOptions scopeOptions = _scopeOptions;

		if (_readsConfiguration)
		{
			services.TryAddSingleton<IDataConnectionFactoryProvider, DataConnectionFactoryProvider>();
		}

		// The scopes the provider creates for this database's named connection run their commands as its own do.
		if (_connectionName is { } connectionName)
		{
			services.AddOptions<DataConnectionScopeOptions>(connectionName)
				.Configure<IServiceProvider>((options, provider) =>
				{
					scopeOptions.ResolveInto(options, provider);
					options.Definition = sqlDialect;
				});
		}

		services.TryAddSingleton<IDataSqlMapper, DataSqlMapper>();
		Add(services, key, typeof(DataDatabaseDialect), ServiceLifetime.Singleton, _ => new DataDatabaseDialect(sqlDialect));
		Add(services, key, typeof(IDataConnectionFactory), ServiceLifetime.Singleton, connectionFactory);
		Add(services, key, typeof(IDataConnectionScopeFactory), ServiceLifetime.Singleton, provider =>
			new DataConnectionScopeFactory(Required<IDataConnectionFactory>(provider, key), sqlDialect, scopeOptions.Resolve(provider)));
		Add(services, key, typeof(IDataConnectionScope), ServiceLifetime.Scoped, provider =>
			Required<IDataConnectionScopeFactory>(provider, key).CreateScope());
		Add(services, key, typeof(IDataSqlServiceAccessor), ServiceLifetime.Singleton, provider =>
			new DataSqlServiceAccessor(
				CreateSqlBuilder(Required<IDataConnectionFactory>(provider, key).Dialect, sqlDialect, sqlBuilderOptions),
				provider.GetRequiredService<IDataSqlMapper>()));
		Add(services, key, typeof(IDataUnitOfWork), ServiceLifetime.Scoped, provider =>
			new DataUnitOfWork(
				Required<IDataConnectionScope>(provider, key),
				Required<IDataSqlServiceAccessor>(provider, key),
				Optional<IDataCommandInterceptor>(provider, key)));

		foreach (Action<IServiceCollection> registration in _registrations)
		{
			registration(services);
		}

		if (_validateOnStart)
		{
			services.AddOptions<DataStartupCheck>(key as string ?? Options.Options.DefaultName)
				.Configure<IServiceProvider>((_, provider) => DataStartupCheck.Run(key, provider))
				.ValidateOnStart();
		}

		// Always registered, even empty: it carries this database's telemetry options.
		IDataExtensions.AddInterceptorChain(services, key, _telemetry);
	}

	private static IDataSqlBuilder CreateSqlBuilder(SqlDialect dialect, SqlDialectDefinition? definition, DataSqlBuilderOptions options)
	{
		if (definition is null)
		{
			return new DataSqlBuilderFactory(options).Create(dialect);
		}

		// Parameters are typed by the connection's dialect: a definition of another one would write SQL the database does
		// not read, with parameters it does not expect.
		return definition.Dialect == dialect
			? new DataSqlBuilder(definition, options)
			: throw new InvalidOperationException(
				$"The SQL dialect definition '{definition.GetType().Name}' writes {definition.Dialect}, but the database is {dialect}.");
	}

	private DataBuilder UseProvider(string providerInvariantName, string connectionString)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
		return Use(_ => new DataConnectionFactory(providerInvariantName, connectionString));
	}

	private DataBuilder Use(Func<IServiceProvider, IDataConnectionFactory> connectionFactory)
	{
		if (_connectionFactory is not null)
		{
			throw new InvalidOperationException("A database takes exactly one Use… call; this one is already configured.");
		}

		_connectionFactory = connectionFactory;
		return this;
	}

	private static void Add(IServiceCollection services, object? key, Type serviceType, ServiceLifetime lifetime, Func<IServiceProvider, object> factory) =>
		services.Add(key is null
			? new ServiceDescriptor(serviceType, factory, lifetime)
			: new ServiceDescriptor(serviceType, key, (provider, _) => factory(provider), lifetime));

	// Marks a database registered by AddXData.
	private sealed class DatabaseRegistered;

	private static T Required<T>(IServiceProvider provider, object? key)
		where T : notnull =>
		key is null ? provider.GetRequiredService<T>() : provider.GetRequiredKeyedService<T>(key);

	private static T? Optional<T>(IServiceProvider provider, object? key)
		where T : class =>
		key is null ? provider.GetService<T>() : provider.GetKeyedService<T>(key);
}

/// <summary>The dialect definition a database writes its SQL and its health check's ping with, when it set one.</summary>
internal sealed record DataDatabaseDialect(SqlDialectDefinition? Definition);

/// <summary>The startup check of a database: the options instance the host validates when it starts.</summary>
internal sealed class DataStartupCheck
{
	/// <summary>Builds the factory and creates a connection without opening it (the provider parses the connection string),
	/// then the scope factory (a <c>UseSqlDialect</c> definition writes the connection's dialect).</summary>
	/// <exception cref="Microsoft.Extensions.Options.OptionsValidationException">The database is misconfigured; the message names it.</exception>
	[SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "Any failure of the database's configuration is reported as the startup check's answer.")]
	public static void Run(object? key, IServiceProvider provider)
	{
		string name = key as string ?? "default";
		try
		{
			IDataConnectionFactory factory = key is null
				? provider.GetRequiredService<IDataConnectionFactory>()
				: provider.GetRequiredKeyedService<IDataConnectionFactory>(key);
			using DbConnection connection = factory.CreateConnection();

			// The scope factory checks the database's UseSqlDialect definition writes the connection's dialect.
			_ = key is null
				? provider.GetRequiredService<IDataConnectionScopeFactory>()
				: provider.GetRequiredKeyedService<IDataConnectionScopeFactory>(key);
		}
		catch (Exception exception)
		{
			throw new Microsoft.Extensions.Options.OptionsValidationException(
				key as string ?? Options.Options.DefaultName,
				typeof(DataStartupCheck),
				[$"The database '{name}' is misconfigured: {exception.Message}"]);
		}
	}
}
