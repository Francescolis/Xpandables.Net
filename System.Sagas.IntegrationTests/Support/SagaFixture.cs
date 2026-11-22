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
using System.Events.Data.Scripts;
using System.Events.IntegrationEvents;
using System.Sagas.Data;
using System.Sagas.Tests.Support;
using System.Text.Json;

using DotNet.Testcontainers.Containers;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Testcontainers.MsSql;
using Testcontainers.PostgreSql;

namespace System.Sagas.IntegrationTests.Support;

/// <summary>A database server in a container, with the event and saga tables, and the saga stack over it.</summary>
public abstract class SagaFixture : IAsyncLifetime
{
	private IContainer? _container;

	public string ConnectionString { get; private set; } = "";

	public abstract SqlDialect Dialect { get; }

	protected abstract IEventTableScriptProvider EventScripts { get; }

	protected abstract IContainer CreateContainer();

	protected abstract string GetConnectionString(IContainer container);

	public abstract DbDataSource CreateDataSource();

	public async Task InitializeAsync()
	{
		_container = CreateContainer();
		await _container.StartAsync();
		ConnectionString = GetConnectionString(_container);
		await ExecuteAsync(EventScripts.GetCreateAllTablesScript());
		await ExecuteAsync(SagaTableScriptProviders.For(Dialect).GetCreateTablesScript());
		await ExecuteAsync(SagaTableScriptProviders.For(Dialect).GetCreateTablesScript());   // only missing objects: runs twice
	}

	public async Task DisposeAsync()
	{
		if (_container is not null)
		{
			await _container.DisposeAsync();
		}
	}

	public async Task<object?> ScalarAsync(string sql)
	{
		await using DbDataSource dataSource = CreateDataSource();
		await using DbConnection connection = await dataSource.OpenConnectionAsync();
		await using DbCommand command = connection.CreateCommand();
		command.CommandText = sql;
		return await command.ExecuteScalarAsync();
	}

	public async Task ExecuteAsync(string sql)
	{
		await using DbDataSource dataSource = CreateDataSource();
		await using DbConnection connection = await dataSource.OpenConnectionAsync();
		await using DbCommand command = connection.CreateCommand();
		command.CommandText = sql;
		_ = await command.ExecuteNonQueryAsync();
	}

	public ServiceProvider CreateProvider(Participants script, Action<IServiceCollection>? configure = null)
	{
		var services = new ServiceCollection();
		_ = services.AddLogging();
		_ = services.AddXData(data => data.UseDataSource(CreateDataSource(), Dialect));
		_ = services.AddXSystemSagasIntegrationTestsCacheTypes();
		var options = new JsonSerializerOptions();
		options.TypeInfoResolverChain.Add(TestJsonContext.Default);
		options.TypeInfoResolverChain.Add(SagaJsonContext.Default);
		_ = services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(options));
		_ = services.AddSingleton(script);
		_ = services
			.AddXEventConverterProvider()
			.AddXEventConverters()
			.AddXOutboxStore()
			.AddXInboxStore()
			.AddXScheduler()
			.AddXSagas()
			.AddXSaga<OrderSaga>()
			.AddXIntegrationEventConsumer<ProcessPaymentRequested, PaymentsParticipant>()
			.AddXIntegrationEventConsumer<RefundPaymentRequested, RefundsParticipant>()
			.AddXIntegrationEventConsumer<ReserveInventoryRequested, InventoryParticipant>()
			.AddXIntegrationEventConsumer<ReleaseInventoryRequested, ReleaseParticipant>()
			.AddXIntegrationEventConsumer<CreateDeliveryRequested, DeliveryParticipant>()
			.AddXIntegrationEventConsumer<NotifyCustomerRequested, NotificationParticipant>();
		configure?.Invoke(services);
		return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
	}

	public static async Task EnqueueAsync(IServiceProvider provider, params IIntegrationEvent[] events)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync(events);
	}

	public static async Task RelayAsync(IServiceProvider provider, int runs = 20)
	{
		IScheduler scheduler = provider.GetRequiredService<IScheduler>();
		for (int run = 0; run < runs; run++)
		{
			_ = await scheduler.ScheduleAsync();
		}
	}
}

public sealed class SqlServerSagaFixture : SagaFixture
{
	public override SqlDialect Dialect => SqlDialect.SqlServer;

	protected override IEventTableScriptProvider EventScripts { get; } = new SqlServerEventTableScripts();

	protected override IContainer CreateContainer() => new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

	protected override string GetConnectionString(IContainer container) => ((MsSqlContainer)container).GetConnectionString();

	public override DbDataSource CreateDataSource() => SqlClientFactory.Instance.CreateDataSource(ConnectionString);
}

public sealed class PostgreSqlSagaFixture : SagaFixture
{
	public override SqlDialect Dialect => SqlDialect.PostgreSql;

	protected override IEventTableScriptProvider EventScripts { get; } = new PostgreSqlEventTableScripts();

	protected override IContainer CreateContainer() => new PostgreSqlBuilder("postgres:16-alpine").Build();

	protected override string GetConnectionString(IContainer container) => ((PostgreSqlContainer)container).GetConnectionString();

	public override DbDataSource CreateDataSource() => NpgsqlDataSource.Create(ConnectionString);
}
