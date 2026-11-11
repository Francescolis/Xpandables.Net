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
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;
using System.Data.IntegrationTests.Support;
using System.Globalization;
using System.Handlers;
using System.Handlers.Generated;
using System.Net;
using System.Results;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;

namespace System.Data.IntegrationTests;

/// <summary>A5 on real servers: a repeated key replays, two concurrent requests with one key commit once.</summary>
public abstract class IdempotencyTests<TFixture>(TFixture db) : IClassFixture<TFixture>, IAsyncLifetime
	where TFixture : DatabaseFixture
{
	private const string RequestName = "Shop.PlaceOrder";
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
	private readonly BeforeDelete _beforeDelete = new();

	public async Task InitializeAsync()
	{
		await db.ExecuteAsync(IdempotencyTableScripts.GetDropTableScript(db.Dialect));
		await db.ExecuteAsync(IdempotencyTableScripts.GetCreateTableScript(db.Dialect));
		await db.RecreateAsync(
			"IdempotentOrders",
			$"CREATE TABLE {db.Q("IdempotentOrders")} ({db.Q("Id")} {db.Ddl.Guid} NOT NULL PRIMARY KEY, {db.Q("Name")} {db.Ddl.Text} NOT NULL)");
	}

	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task RepeatedKey_ReturnsTheStoredResponse_AndWritesNothing()
	{
		var gate = new OrderGate(expected: 1);
		await using ServiceProvider provider = CreateProvider(gate);

		Result<Guid> first = await SendAsync(provider, new PlaceOrder("ada") { IdempotencyKey = "key-1" });
		Result<Guid> second = await SendAsync(provider, new PlaceOrder("ada") { IdempotencyKey = "key-1" });

		Assert.Equal(HttpStatusCode.Created, first.StatusCode);
		Assert.Equal(HttpStatusCode.Created, second.StatusCode);
		Assert.Equal(first.Value, second.Value);
		Assert.Equal(1, gate.Runs);
		Assert.Equal(1L, await CountOrdersAsync());
	}

	[Fact]
	public async Task ConcurrentDuplicates_CommitOnce_TheOtherGets409()
	{
		var gate = new OrderGate(expected: 2);
		await using ServiceProvider provider = CreateProvider(gate);

		// The token stops the sends themselves on timeout: none keeps running past the provider's disposal.
		using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
		object[] outcomes = await Task.WhenAll(
			OutcomeAsync(SendAsync(provider, new PlaceOrder("ada") { IdempotencyKey = "key-2" }, timeout.Token)),
			OutcomeAsync(SendAsync(provider, new PlaceOrder("ada") { IdempotencyKey = "key-2" }, timeout.Token)));

		Result<Guid> winner = Assert.Single(outcomes.OfType<Result<Guid>>());
		ResultException loser = Assert.Single(outcomes.OfType<ResultException>());
		Assert.Equal(HttpStatusCode.Created, winner.StatusCode);
		Assert.Equal(HttpStatusCode.Conflict, loser.Result.StatusCode);

		// The loser lost on the key: a deadlock victim or a lock timeout re-reading the winner would also be a 409.
		DbException failure = Assert.IsAssignableFrom<DbException>(loser.InnerException);
		string expectedCode = db.Dialect switch
		{
			SqlDialect.SqlServer => "2627",
			SqlDialect.PostgreSql => "23505",
			SqlDialect.MySql => "1062",
			SqlDialect.Oracle => "ORA-00001",
			_ => throw new InvalidOperationException($"No unique-key code for {db.Dialect}."),
		};
		Assert.Equal(expectedCode, ((DataSqlBuilder)db.Builder).Definition.GetErrorCode(failure));
		Assert.Equal(2, gate.Runs);
		Assert.Equal(1L, await CountOrdersAsync());

		Result<Guid> replay = await SendAsync(provider, new PlaceOrder("ada") { IdempotencyKey = "key-2" });
		Assert.Equal(winner.Value, replay.Value);

		static async Task<object> OutcomeAsync(Task<Result<Guid>> send)
		{
			try
			{
				return await send;
			}
			catch (ResultException exception)
			{
				return exception;
			}
		}
	}

	/// <summary>Two callers choosing one key: the scope keeps their entries apart.</summary>
	[Fact]
	public async Task SameKey_DifferentScope_RunsTheHandlerAgain()
	{
		var gate = new OrderGate(expected: 1);
		await using ServiceProvider provider = CreateProvider(gate);

		Result<Guid> ada = await SendAsync(
			provider, new PlaceOrder("ada") { IdempotencyKey = "key-s1", IdempotencyScope = "tenant-a" });
		Result<Guid> bob = await SendAsync(
			provider, new PlaceOrder("bob") { IdempotencyKey = "key-s1", IdempotencyScope = "tenant-b" });
		Result<Guid> unscoped = await SendAsync(provider, new PlaceOrder("cy") { IdempotencyKey = "key-s1" });

		Assert.Equal(3, gate.Runs);
		Assert.Equal(3, new[] { ada.Value, bob.Value, unscoped.Value }.Distinct().Count());
		Assert.Equal(3L, await CountOrdersAsync());
	}

	[Fact]
	public async Task SameKey_SameScope_Replays()
	{
		var gate = new OrderGate(expected: 1);
		await using ServiceProvider provider = CreateProvider(gate);

		Result<Guid> first = await SendAsync(
			provider, new PlaceOrder("ada") { IdempotencyKey = "key-s2", IdempotencyScope = "tenant-a" });
		Result<Guid> replay = await SendAsync(
			provider, new PlaceOrder("ada") { IdempotencyKey = "key-s2", IdempotencyScope = "tenant-a" });

		Assert.Equal(1, gate.Runs);
		Assert.Equal(first.Value, replay.Value);
		Assert.Equal(1L, await CountOrdersAsync());
	}

	/// <summary>
	/// The store deletes an entry it read as expired only while it is still expired: request 2 reads the expired entry;
	/// request 1 deletes it and saves a live one for the key, holding its locks; request 2's delete waits for them and,
	/// once request 1 commits, matches nothing.
	/// </summary>
	[Fact]
	public async Task ExpiredEntry_RenewedWhileItsDeleteWaits_StaysLive()
	{
		await using ServiceProvider provider = CreateProvider(new OrderGate(expected: 1));
		DateTime now = TimeProvider.System.GetUtcNow().UtcDateTime;
		await using (AsyncServiceScope seed = provider.CreateAsyncScope())
		{
			await Store(seed).SaveAsync(Entry("key-3", now.AddHours(-1), statusCode: 200), CancellationToken.None);
		}

		var readExpired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var renewed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

		// Request 2 reads the entry as expired and stops before its delete.
		await using AsyncServiceScope second = provider.CreateAsyncScope();
		await using IDataTransaction transaction2 = await UnitOfWork(second).BeginTransactionAsync();
		_beforeDelete.Action = async () =>
		{
			_beforeDelete.Action = null;
			readExpired.SetResult();
			await renewed.Task.WaitAsync(Timeout);
		};

		try
		{
			Task<IdempotencyEntry?> find =
				Store(second).FindAsync("key-3", RequestName, null, CancellationToken.None).AsTask();
			await readExpired.Task.WaitAsync(Timeout);

			// Request 1 deletes the expired entry and saves a live one; its transaction holds the locks.
			await using AsyncServiceScope first = provider.CreateAsyncScope();
			await using IDataTransaction transaction1 = await UnitOfWork(first).BeginTransactionAsync();
			Assert.Null(await Store(first).FindAsync("key-3", RequestName, null, CancellationToken.None));
			await Store(first).SaveAsync(Entry("key-3", now.AddHours(1), statusCode: 201), CancellationToken.None);

			// Request 2's delete runs and waits for request 1's locks.
			renewed.SetResult();
			Assert.NotSame(find, await Task.WhenAny(find, Task.Delay(TimeSpan.FromSeconds(2))));

			await transaction1.CommitAsync();
			Assert.Null(await find.WaitAsync(Timeout));
			await transaction2.CommitAsync();
		}
		finally
		{
			// A failure above must not leave request 2's delete parked while its scope is disposed.
			renewed.TrySetResult();
			_beforeDelete.Action = null;
		}

		await using AsyncServiceScope check = provider.CreateAsyncScope();
		IdempotencyEntry? live = await Store(check).FindAsync("key-3", RequestName, null, CancellationToken.None);
		Assert.Equal(201, live?.StatusCode);
	}

	/// <summary>SQL Server's and MySQL's default collations ignore case; the scripts declare binary ones.</summary>
	[Fact]
	public async Task KeysDifferingInCase_AreDistinct()
	{
		await using ServiceProvider provider = CreateProvider(new OrderGate(expected: 1));
		DateTime expiresOn = TimeProvider.System.GetUtcNow().UtcDateTime.AddHours(1);
		await using (AsyncServiceScope seed = provider.CreateAsyncScope())
		{
			await Store(seed).SaveAsync(Entry("case-key", expiresOn, statusCode: 201), CancellationToken.None);
		}

		await using (AsyncServiceScope other = provider.CreateAsyncScope())
		{
			string otherName = RequestName.ToUpperInvariant();
			Assert.Null(await Store(other).FindAsync("CASE-KEY", RequestName, null, CancellationToken.None));
			Assert.Null(await Store(other).FindAsync("case-key", otherName, null, CancellationToken.None));
			await Store(other).SaveAsync(Entry("CASE-KEY", expiresOn, statusCode: 200), CancellationToken.None);
		}

		await using AsyncServiceScope check = provider.CreateAsyncScope();
		Assert.Equal(
			201, (await Store(check).FindAsync("case-key", RequestName, null, CancellationToken.None))?.StatusCode);
		Assert.Equal(
			200, (await Store(check).FindAsync("CASE-KEY", RequestName, null, CancellationToken.None))?.StatusCode);
	}

	/// <summary>A response past Oracle's string bind limits (4,000 and 32,767 bytes) round-trips whole.</summary>
	[Theory]
	[InlineData(5_000)]
	[InlineData(40_000)]
	public async Task LargeResponse_RoundTrips(int length)
	{
		await using ServiceProvider provider = CreateProvider(new OrderGate(expected: 1));
		string key = $"large-{length}";
		string json = $"\"{new string('x', length)}\"";
		IdempotencyEntry entry =
			Entry(key, TimeProvider.System.GetUtcNow().UtcDateTime.AddHours(1), statusCode: 201) with
			{
				ResponseJson = json,
			};
		await using (AsyncServiceScope save = provider.CreateAsyncScope())
		{
			await Store(save).SaveAsync(entry, CancellationToken.None);
		}

		await using AsyncServiceScope find = provider.CreateAsyncScope();
		Assert.Equal(json, (await Store(find).FindAsync(key, RequestName, null, CancellationToken.None))?.ResponseJson);
	}

	private static IIdempotencyStore Store(AsyncServiceScope scope) =>
		scope.ServiceProvider.GetRequiredService<IIdempotencyStore>();

	private static IDataUnitOfWork UnitOfWork(AsyncServiceScope scope) =>
		scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>();

	private static IdempotencyEntry Entry(string key, DateTime expiresOn, int statusCode) => new()
	{
		Key = key,
		RequestName = RequestName,
		StatusCode = statusCode,
		ResponseJson = "\"order\"",
		CreatedOn = expiresOn.AddHours(-2),
		ExpiresOn = expiresOn,
	};

	private ServiceProvider CreateProvider(OrderGate gate)
	{
		var services = new ServiceCollection();
		services.AddXData(data => data
			.UseDataSource(db.ProviderFactory.CreateDataSource(db.FullConnectionString), db.Dialect)
			.AddInterceptor<BeforeDeleteInterceptor>());
		services.AddXJsonSerializerOptions(options =>
			options.SerializerOptions.TypeInfoResolverChain.Insert(0, IdempotencyJsonContext.Default));
		services.AddXDataIdempotencyStore();
		services.AddXMediator();
		services.AddXSystemDataIntegrationTestsHandlers();
		services.AddSingleton(gate);
		services.AddSingleton(_beforeDelete);
		return services.BuildServiceProvider();
	}

	private static async Task<Result<Guid>> SendAsync(
		ServiceProvider provider,
		PlaceOrder order,
		CancellationToken cancellationToken = default)
	{
		// One scope per request: its own connection and transaction, as two HTTP requests have.
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IMediator>()
			.SendAsync<PlaceOrder, Result<Guid>>(order, cancellationToken);
	}

	private async Task<long> CountOrdersAsync()
	{
		await using DbCommand command = db.Connection.CreateCommand();
		command.CommandText = $"SELECT COUNT(*) FROM {db.Q("IdempotentOrders")}";
		return Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
	}
}

public sealed class SqlServerIdempotencyTests(SqlServerFixture db) : IdempotencyTests<SqlServerFixture>(db);

public sealed class PostgreSqlIdempotencyTests(PostgreSqlFixture db) : IdempotencyTests<PostgreSqlFixture>(db);

public sealed class MySqlIdempotencyTests(MySqlFixture db) : IdempotencyTests<MySqlFixture>(db);

public sealed class OracleIdempotencyTests(OracleFixture db) : IdempotencyTests<OracleFixture>(db);

public sealed record PlaceOrder(string Name) : IRequest<Result<Guid>>, IIdempotentRequest, IRequiresDataUnitOfWork
{
	public string IdempotencyKey { get; init; } = "";

	public string? IdempotencyScope { get; init; }
}

/// <summary>Holds every handler run until <c>expected</c> runs arrived: both concurrent requests are inside their
/// transactions, past the key lookup, before either writes.</summary>
public sealed class OrderGate(int expected)
{
	private readonly TaskCompletionSource _all = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private int _runs;

	public int Runs => Volatile.Read(ref _runs);

	public Task ArriveAsync()
	{
		if (Interlocked.Increment(ref _runs) >= expected)
		{
			_all.TrySetResult();
		}

		return _all.Task.WaitAsync(TimeSpan.FromSeconds(30));
	}
}

public sealed class PlaceOrderHandler(IDataUnitOfWork unitOfWork, OrderGate gate)
	: IRequestHandler<PlaceOrder, Result<Guid>>
{
	public async ValueTask<Result<Guid>> HandleAsync(PlaceOrder request, CancellationToken cancellationToken = default)
	{
		await gate.ArriveAsync();
		var order = new IdempotentOrder { Id = Guid.NewGuid(), Name = request.Name };
		await unitOfWork.GetRepository<IdempotentOrder>().InsertAsync(order, cancellationToken);
		return Result.Created(order.Id);
	}
}

[DataRecord]
[Table("IdempotentOrders")]
public sealed class IdempotentOrder
{
	[Key]
	[Column("Id")]
	public required Guid Id { get; init; }

	[Column("Name")]
	[StringLength(200)]
	public required string Name { get; init; }
}

/// <summary>An action to run once before the next DELETE of an idempotency entry, while the test stages a
/// race.</summary>
public sealed class BeforeDelete
{
	public Func<Task>? Action { get; set; }
}

public sealed class BeforeDeleteInterceptor(BeforeDelete beforeDelete) : DataCommandInterceptor
{
	public override async ValueTask CommandExecutingAsync(
		DataCommandContext context,
		CancellationToken cancellationToken = default)
	{
		if (beforeDelete.Action is { } action
			&& context.CommandText.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase)
			&& context.CommandText.Contains(IdempotencyTableScripts.TableName, StringComparison.Ordinal))
		{
			await action();
		}
	}
}

[JsonSerializable(typeof(Result<Guid>))]
internal sealed partial class IdempotencyJsonContext : JsonSerializerContext;
