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
using System.Events;
using System.Events.Data.Scripts;
using System.Events.IntegrationEvents;
using System.Sagas.Data;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Sagas.Tests.Support;

/// <summary>A SQLite database with the event and saga tables, and the whole stack over it: outbox, relay (in process),
/// inbox, the order saga and its participants.</summary>
internal sealed class SagaSqliteHost : IDisposable
{
	private readonly string _file = Path.Combine(Path.GetTempPath(), $"sagas-{Guid.NewGuid():N}.db");

	public SagaSqliteHost()
	{
		using SqliteConnection connection = Open();
		using SqliteCommand create = connection.CreateCommand();
		create.CommandText = new SqliteEventTableScripts().GetCreateAllTablesScript() + Environment.NewLine
			+ SagaTableScriptProviders.Sqlite.GetCreateTablesScript();
		_ = create.ExecuteNonQuery();
	}

	public Participants Script { get; } = new();

	public SqliteConnection Open()
	{
		var connection = new SqliteConnection($"Data Source={_file};Pooling=False");
		connection.Open();
		return connection;
	}

	public ServiceProvider CreateProvider(Action<IServiceCollection>? configure = null, bool withSagaJsonContext = true)
	{
		var services = new ServiceCollection();
		_ = services.AddLogging();
		_ = services.AddXData(data => data.UseDataSource(
			SqliteFactory.Instance.CreateDataSource($"Data Source={_file};Pooling=False;Default Timeout=30"), SqlDialect.SQLite));
		_ = services.AddXSystemSagasTestsCacheTypes();
		var options = new JsonSerializerOptions();
		options.TypeInfoResolverChain.Add(TestJsonContext.Default);
		options.TypeInfoResolverChain.Add(ModelJsonContext.Default);
		if (withSagaJsonContext)
		{
			options.TypeInfoResolverChain.Add(SagaJsonContext.Default);
		}

		_ = services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(options));
		_ = services.AddSingleton(Script);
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

	/// <summary>Runs the relay until a run delivers nothing more.</summary>
	public static async Task RelayAsync(IServiceProvider provider, int runs = 20)
	{
		IScheduler scheduler = provider.GetRequiredService<IScheduler>();
		for (int run = 0; run < runs; run++)
		{
			_ = await scheduler.ScheduleAsync();
		}
	}

	public object? Scalar(string sql)
	{
		using SqliteConnection connection = Open();
		using SqliteCommand command = connection.CreateCommand();
		command.CommandText = sql;
		return command.ExecuteScalar();
	}

	public void Dispose()
	{
		SqliteConnection.ClearAllPools();
		File.Delete(_file);
	}

	public static IJsonTypeInfoResolver Resolver => JsonTypeInfoResolver.Combine(TestJsonContext.Default, ModelJsonContext.Default, SagaJsonContext.Default);
}
