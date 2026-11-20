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
using System.Sagas.IntegrationTests.Support;
using System.Sagas.Tests.Support;

using Microsoft.EntityFramework;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace System.Sagas.IntegrationTests;

/// <summary>The saga stack on a real database server: the whole flow through the outbox, relay and inbox, concurrent
/// updates and starts, the monitoring queries and the purge.</summary>
public abstract class SagaDatabaseTests(SagaFixture fixture)
{
	protected SagaFixture Fixture { get; } = fixture;

	private static async Task<SagaInstance> InstanceAsync(IServiceProvider provider, Guid orderId)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		SagaLookup lookup = await scope.ServiceProvider.GetRequiredService<ISagaStore>().FindAsync("Test.Order", "k:" + orderId.ToString("N"))
			?? throw new InvalidOperationException("no instance");
		return lookup.Instance;
	}

	[Fact]
	public async Task AnOrder_RunsToCompletion()
	{
		await using ServiceProvider provider = Fixture.CreateProvider(new Participants());
		var orderId = Guid.CreateVersion7();

		await SagaFixture.EnqueueAsync(provider, new OrderPlaced { OrderId = orderId, Total = 10m });
		await SagaFixture.RelayAsync(provider);

		SagaInstance instance = await InstanceAsync(provider, orderId);
		Assert.Equal(SagaStatus.Completed, instance.Status);
		Assert.Equal(5L, instance.Version);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IReadOnlyList<SagaHistoryRecord> history = await scope.ServiceProvider.GetRequiredService<ISagaStore>().ReadHistoryAsync(instance.Id);
		Assert.Equal(SagaHistoryKind.Created, history[0].Kind);
		Assert.Equal(SagaHistoryKind.Completed, history[^1].Kind);
	}

	[Fact]
	public async Task ARejectedDelivery_IsCompensated()
	{
		var script = new Participants { DeliveryRejects = true };
		await using ServiceProvider provider = Fixture.CreateProvider(script);
		var orderId = Guid.CreateVersion7();

		await SagaFixture.EnqueueAsync(provider, new OrderPlaced { OrderId = orderId, Total = 10m });
		await SagaFixture.RelayAsync(provider);

		Assert.Equal(SagaStatus.Compensated, (await InstanceAsync(provider, orderId)).Status);
		Assert.Equal(1, script.Refunds);
		Assert.Equal(1, script.Releases);
	}

	[Fact]
	public async Task TwoConcurrentUpdatesOfOneInstance_OneWins()
	{
		await using ServiceProvider provider = Fixture.CreateProvider(new Participants { PaymentSilent = true });
		var orderId = Guid.CreateVersion7();
		await SagaFixture.EnqueueAsync(provider, new OrderPlaced { OrderId = orderId, Total = 10m });
		await SagaFixture.RelayAsync(provider);
		SagaInstance instance = await InstanceAsync(provider, orderId);

		async Task UpdateAsync(string state)
		{
			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			await scope.ServiceProvider.GetRequiredService<ISagaStore>().UpdateAsync(new SagaWrite
			{
				Instance = instance with { CurrentState = state, Version = instance.Version + 1 },
				ExpectedVersion = instance.Version,
			});
		}

		Task first = UpdateAsync("A");
		Task second = UpdateAsync("B");
		Exception? failure = await Record.ExceptionAsync(() => Task.WhenAll(first, second));

		Assert.IsType<SagaConcurrencyException>(failure);
		Assert.Equal(1, new[] { first, second }.Count(task => task.IsCompletedSuccessfully));
		SagaInstance stored = await InstanceAsync(provider, orderId);
		Assert.Equal(instance.Version + 1, stored.Version);
		Assert.Contains(stored.CurrentState, new[] { "A", "B" });
	}

	[Fact]
	public async Task TwoStartsWithOneKey_OneIsAConflict()
	{
		await using ServiceProvider provider = Fixture.CreateProvider(new Participants());
		string key = "k:" + Guid.CreateVersion7().ToString("N");
		DateTimeOffset now = DateTimeOffset.UtcNow;

		async Task InsertAsync()
		{
			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			await scope.ServiceProvider.GetRequiredService<ISagaStore>().InsertAsync(new SagaWrite
			{
				Instance = new SagaInstance
				{
					Id = Guid.CreateVersion7(),
					Name = "Test.Order",
					DefinitionVersion = 1,
					CorrelationId = "c",
					Status = SagaStatus.Running,
					CurrentState = "Payment",
					Data = "{}",
					Version = 1,
					CreatedOn = now,
					ModifiedOn = now,
				},
				NewKeys = [new SagaCorrelationKey(key)],
			});
		}

		Task first = InsertAsync();
		Task second = InsertAsync();
		Exception? failure = await Record.ExceptionAsync(() => Task.WhenAll(first, second));

		Assert.IsType<SagaConcurrencyException>(failure);
		Assert.Equal(1L, Convert.ToInt64(await Fixture.ScalarAsync(Quote($"SELECT COUNT(*) FROM {Table("SagaCorrelation")} WHERE {Column("CorrelationKey")} = '{key}'"))));
	}

	[Fact]
	public async Task TheMonitoringQueries_AndThePurge_Work()
	{
		await using ServiceProvider provider = Fixture.CreateProvider(new Participants());
		var orderId = Guid.CreateVersion7();
		await SagaFixture.EnqueueAsync(provider, new OrderPlaced { OrderId = orderId, Total = 10m });
		await SagaFixture.RelayAsync(provider);

		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		ISagaStore store = scope.ServiceProvider.GetRequiredService<ISagaStore>();
		Assert.True((await store.CountByStatusAsync("Test.Order"))[SagaStatus.Completed] >= 1);
		_ = await store.CountActiveByVersionAsync();
		_ = await store.CountOverdueAsync(DateTimeOffset.UtcNow);

		int seen = 0;
		await foreach (SagaInstance instance in store.QueryAsync(new SagaQuery { Name = "Test.Order", Status = SagaStatus.Completed, Skip = 0, Take = 5 }))
		{
			Assert.Equal(SagaStatus.Completed, instance.Status);
			seen++;
		}

		Assert.InRange(seen, 1, 5);
		Assert.True(await store.PurgeAsync(DateTimeOffset.UtcNow.AddMinutes(1), 1000) >= 1);
		Assert.Null(await store.FindAsync("Test.Order", "k:" + orderId.ToString("N")));
		_ = await store.PruneHistoryAsync(DateTimeOffset.UtcNow.AddMinutes(1), 1000);
	}

	protected string Table(string name) => Fixture.Dialect == SqlDialect.SqlServer ? $"[Saga].[{name}]" : $"\"Saga\".\"{name}\"";

	protected string Column(string name) => Fixture.Dialect == SqlDialect.SqlServer ? $"[{name}]" : $"\"{name}\"";

	private static string Quote(string sql) => sql;
}

public sealed class PostgreSqlSagaDatabaseTests(PostgreSqlSagaFixture fixture) : SagaDatabaseTests(fixture), IClassFixture<PostgreSqlSagaFixture>;

public sealed class SqlServerSagaDatabaseTests(SqlServerSagaFixture fixture) : SagaDatabaseTests(fixture), IClassFixture<SqlServerSagaFixture>
{
	/// <summary>An EF Core context built on the events unit of work's connection joins its transaction (RFC 0001, phase 0
	/// item c, on SQL Server): its save is kept or undone with the saga's writes.</summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task AnEfCoreContext_JoinsTheEventsUnitOfWork(bool commit)
	{
		await Fixture.ExecuteAsync("IF OBJECT_ID('dbo.EfOrders', 'U') IS NULL CREATE TABLE dbo.EfOrders (Id UNIQUEIDENTIFIER PRIMARY KEY, Note NVARCHAR(100) NOT NULL)");
		await using ServiceProvider provider = Fixture.CreateProvider(new Participants());
		var id = Guid.CreateVersion7();
		var orderId = Guid.CreateVersion7();

		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredKeyedService<IDataUnitOfWork>(System.Events.EventStoreServiceKeys.UnitOfWork);
			IDataTransaction transaction = await unitOfWork.BeginTransactionAsync();
			await using (transaction)
			{
				// A saga start through the outbox, and an EF Core entity, in one transaction.
				await scope.ServiceProvider.GetRequiredService<System.Events.IntegrationEvents.IOutboxStore>()
					.EnqueueAsync([new OrderPlaced { OrderId = orderId, Total = 1m }]);
				DbConnection connection = unitOfWork.ConnectionScope.Connection;
#pragma warning disable IL2026, IL3050 // EF Core is not trimmed in this test.
				await using var context = new EfContext(new DbContextOptionsBuilder<EfContext>().UseSqlServer(connection).Options);
#pragma warning restore IL2026, IL3050
				var entities = new EntityUnitOfWork<EfContext>(context, scope.ServiceProvider);
				_ = await entities.UseTransactionAsync(transaction.DbTransaction);
				_ = context.Orders.Add(new EfOrder { Id = id, Note = "joined" });
				_ = await entities.SaveChangesAsync();

				if (commit)
				{
					await transaction.CommitAsync();
				}
				else
				{
					await transaction.RollbackAsync();
				}
			}
		}

		long expected = commit ? 1 : 0;
		Assert.Equal(expected, Convert.ToInt64(await Fixture.ScalarAsync($"SELECT COUNT(*) FROM dbo.EfOrders WHERE Id = '{id}'")));
		Assert.Equal(expected, Convert.ToInt64(await Fixture.ScalarAsync(
			$"SELECT COUNT(*) FROM [Event].[EventOutbox] WHERE [EventName] = 'Test.OrderPlaced' AND [EventData] LIKE '%{orderId}%'")));
	}
}

public sealed class EfOrder
{
	public Guid Id { get; set; }
	public string Note { get; set; } = string.Empty;
}

#pragma warning disable IL2026, IL3050
public sealed class EfContext(DbContextOptions<EfContext> options) : DataContext(options)
#pragma warning restore IL2026, IL3050
{
	public DbSet<EfOrder> Orders => Set<EfOrder>();

	protected override void OnModelCreating(ModelBuilder modelBuilder)
	{
		ArgumentNullException.ThrowIfNull(modelBuilder);
		base.OnModelCreating(modelBuilder);
		_ = modelBuilder.Entity<EfOrder>().ToTable("EfOrders", "dbo");
	}
}
