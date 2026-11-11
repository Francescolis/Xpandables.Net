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
using System.Globalization;
using System.Handlers;
using System.Results;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace AspNetCore.Net.Tests;

/// <summary>A5: the Data-backed store on SQLite; the four servers run in System.Data.IntegrationTests.</summary>
public sealed class DataIdempotencyStoreTests : IAsyncLifetime
{
	private readonly string _connectionString = $"Data Source=idempotency-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
	private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 10, 12, 0, 0, TimeSpan.Zero));
	private readonly BeforeDelete _beforeDelete = new();
	private SqliteConnection _keepAlive = null!;
	private ServiceProvider _provider = null!;

	public async Task InitializeAsync()
	{
		DbProviders.RegisterIfNotExists("Microsoft.Data.Sqlite", SqliteFactory.Instance);
		_keepAlive = new SqliteConnection(_connectionString);
		await _keepAlive.OpenAsync();
		await using (SqliteCommand create = _keepAlive.CreateCommand())
		{
			create.CommandText = IdempotencyTableScripts.GetCreateTableScript(SqlDialect.SQLite);
			await create.ExecuteNonQueryAsync();
		}

		var services = new ServiceCollection();
		services.AddSingleton<TimeProvider>(_clock);
		services.AddSingleton<InvoiceRuns>();
		services.AddSingleton(_beforeDelete);
		services.AddXData(data => data.UseSqlite(_connectionString).AddInterceptor<BeforeDeleteInterceptor>());
		services.AddXJsonSerializerOptions(options =>
			options.SerializerOptions.TypeInfoResolverChain.Insert(0, IdempotencyTestJsonContext.Default));
		services.AddXDataIdempotencyStore();
		services.AddXMediator();
		services.AddXRequestHandler<PayInvoice, Result<string>, PayInvoiceHandler>();
		services.AddXDataUnitOfWorkBehavior<PayInvoice, Result<string>>();
		services.AddXIdempotencyBehavior<PayInvoice, Result<string>>();
		_provider = services.BuildServiceProvider();
	}

	public async Task DisposeAsync()
	{
		await _provider.DisposeAsync();
		await _keepAlive.DisposeAsync();
	}

	[Fact]
	public async Task Save_ThenFind_RoundTripsTheEntry()
	{
		IdempotencyEntry entry = Entry("k1", TimeSpan.FromHours(1));

		await WithStoreAsync(store => store.SaveAsync(entry, CancellationToken.None));
		IdempotencyEntry? found = await WithStoreAsync(store =>
			store.FindAsync("k1", entry.RequestName, null, CancellationToken.None));

		Assert.Equal(entry, found);
		Assert.Null(await FindAsync("k1", requestName: "Shop.Other"));
	}

	[Fact]
	public async Task SaveTwice_TheSameKey_Fails()
	{
		await WithStoreAsync(store => store.SaveAsync(Entry("k2", TimeSpan.FromHours(1)), CancellationToken.None));

		await Assert.ThrowsAnyAsync<DbException>(async () =>
			await WithStoreAsync(store => store.SaveAsync(Entry("k2", TimeSpan.FromHours(1)), CancellationToken.None)));
	}

	[Fact]
	public async Task Find_OfAnExpiredEntry_IsNull_AndFreesTheKey()
	{
		await WithStoreAsync(store => store.SaveAsync(Entry("k3", TimeSpan.FromMinutes(5)), CancellationToken.None));
		_clock.Advance(TimeSpan.FromMinutes(6));

		Assert.Null(await FindAsync("k3"));
		await WithStoreAsync(store => store.SaveAsync(Entry("k3", TimeSpan.FromMinutes(5)), CancellationToken.None));
	}

	[Fact]
	public async Task Find_OfAnExpiredEntry_LeavesALiveEntryWrittenMeanwhile()
	{
		// Another request saved a fresh entry for the key between this read of the expired row and its delete.
		await WithStoreAsync(store => store.SaveAsync(Entry("k4", TimeSpan.FromMinutes(5)), CancellationToken.None));
		_clock.Advance(TimeSpan.FromMinutes(6));
		_beforeDelete.Action = async () =>
		{
			_beforeDelete.Action = null;
			await using SqliteCommand renew = _keepAlive.CreateCommand();
			renew.CommandText = $"UPDATE \"{IdempotencyTableScripts.TableName}\" SET \"ExpiresOn\" = $expiresOn";
			_ = renew.Parameters.AddWithValue("$expiresOn", _clock.GetUtcNow().UtcDateTime.AddHours(1));
			_ = await renew.ExecuteNonQueryAsync();
		};

		Assert.Null(await FindAsync("k4"));
		Assert.Null(_beforeDelete.Action);
		Assert.Equal(1L, await CountAsync());
	}

	[Fact]
	public async Task PurgeExpired_DeletesTheOldestExpiredFirst_InBatches()
	{
		for (int minutes = 1; minutes <= 3; minutes++)
		{
			IdempotencyEntry entry = Entry($"p{minutes}", TimeSpan.FromMinutes(minutes));
			await WithStoreAsync(store => store.SaveAsync(entry, CancellationToken.None));
		}

		await WithStoreAsync(store => store.SaveAsync(Entry("live", TimeSpan.FromHours(1)), CancellationToken.None));
		_clock.Advance(TimeSpan.FromMinutes(10));

		Assert.Equal(2, await WithStoreAsync(store => store.PurgeExpiredAsync(2, CancellationToken.None)));
		Assert.Equal(["live", "p3"], await KeysAsync());
		Assert.Equal(1, await WithStoreAsync(store => store.PurgeExpiredAsync(2, CancellationToken.None)));
		Assert.Equal(0, await WithStoreAsync(store => store.PurgeExpiredAsync(2, CancellationToken.None)));
		Assert.Equal(["live"], await KeysAsync());
	}

	[Fact]
	public async Task PurgeExpired_TakesTheEntriesSharingTheLastExpiry_InTheSameBatch()
	{
		await WithStoreAsync(store => store.SaveAsync(Entry("b0", TimeSpan.FromMinutes(1)), CancellationToken.None));
		await WithStoreAsync(store => store.SaveAsync(Entry("b1", TimeSpan.FromMinutes(2)), CancellationToken.None));
		await WithStoreAsync(store => store.SaveAsync(Entry("b2", TimeSpan.FromMinutes(2)), CancellationToken.None));
		_clock.Advance(TimeSpan.FromMinutes(10));

		Assert.Equal(3, await WithStoreAsync(store => store.PurgeExpiredAsync(2, CancellationToken.None)));
		Assert.Empty(await KeysAsync());
	}

	[Fact]
	public async Task Save_InARolledBackTransaction_LeavesNoEntry()
	{
		await using (AsyncServiceScope scope = _provider.CreateAsyncScope())
		{
			await using IDataTransaction transaction =
				await scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>().BeginTransactionAsync();
			await scope.ServiceProvider.GetRequiredService<IIdempotencyStore>()
				.SaveAsync(Entry("rb", TimeSpan.FromHours(1)), CancellationToken.None);
			await transaction.RollbackAsync();
		}

		Assert.Empty(await KeysAsync());
	}

	[Theory] // the columns hold UTC: a local or unspecified time would shift the expiry
	[InlineData(DateTimeKind.Local)]
	[InlineData(DateTimeKind.Unspecified)]
	public async Task Save_OfATimeThatIsNotUtc_Throws(DateTimeKind kind)
	{
		IdempotencyEntry entry = Entry("tz", TimeSpan.FromHours(1));
		DateTime expiresOn = DateTime.SpecifyKind(entry.ExpiresOn, kind);

		IdempotencyEntry[] notUtc = [entry with { ExpiresOn = expiresOn }, entry with { CreatedOn = expiresOn }];

		foreach (IdempotencyEntry invalid in notUtc)
		{
			await Assert.ThrowsAsync<ArgumentException>(async () =>
				await WithStoreAsync(store => store.SaveAsync(invalid, CancellationToken.None)));
		}

		Assert.Empty(await KeysAsync());
	}

	[Theory]
	[InlineData(SqlDialect.SqlServer)]
	[InlineData(SqlDialect.PostgreSql)]
	[InlineData(SqlDialect.MySql)]
	[InlineData(SqlDialect.Oracle)]
	[InlineData(SqlDialect.SQLite)]
	public void Scripts_ExistForEveryDialect(SqlDialect dialect)
	{
		Assert.Contains(
			IdempotencyTableScripts.TableName,
			IdempotencyTableScripts.GetCreateTableScript(dialect),
			StringComparison.Ordinal);
		Assert.Contains(
			IdempotencyTableScripts.TableName,
			IdempotencyTableScripts.GetDropTableScript(dialect),
			StringComparison.Ordinal);
	}

	[Fact]
	public async Task Mediator_RunsTheCommandOncePerKey_OnSqlite()
	{
		Result<string> first = await SendAsync(new PayInvoice("inv-1") { IdempotencyKey = "pay-1" });
		Result<string> replay = await SendAsync(new PayInvoice("inv-1") { IdempotencyKey = "pay-1" });

		Assert.Equal("receipt 1", first.Value);
		Assert.Equal("receipt 1", replay.Value);
		Assert.Equal(1, _provider.GetRequiredService<InvoiceRuns>().Count);
		Assert.Equal(1L, await CountAsync());
	}

	[Fact] // a unit-of-work command dispatching an idempotent one is retried: the replay leaves its commit alone
	public async Task Mediator_Replay_InsideAnOuterTransaction_LetsTheOuterCommit()
	{
		Result<string> first = await SendAsync(new PayInvoice("inv-2") { IdempotencyKey = "pay-2" });

		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		await using IDataTransaction outer =
			await scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>().BeginTransactionAsync();
		Result<string> replay = await scope.ServiceProvider.GetRequiredService<IMediator>()
			.SendAsync<PayInvoice, Result<string>>(new PayInvoice("inv-2") { IdempotencyKey = "pay-2" });
		await outer.CommitAsync();

		Assert.Equal(first.Value, replay.Value);
		Assert.True(outer.IsCommitted);
	}

	[Fact] // the scope is part of the primary key: one key of two callers is two entries
	public async Task SameKey_DifferentScope_AreTwoEntries()
	{
		await WithStoreAsync(store => store.SaveAsync(Entry("sk", TimeSpan.FromHours(1)), CancellationToken.None));
		IdempotencyEntry ada = Entry("sk", TimeSpan.FromHours(1)) with { Scope = "tenant-a", StatusCode = 200 };
		await WithStoreAsync(store => store.SaveAsync(ada, CancellationToken.None));

		Assert.Null(await FindAsync("sk", "tenant-b"));
		Assert.Equal(ada, await FindAsync("sk", "tenant-a"));
		Assert.Null((await FindAsync("sk"))?.Scope);
		Assert.Equal(201, (await FindAsync("sk"))?.StatusCode);
		await Assert.ThrowsAnyAsync<DbException>(async () =>
			await WithStoreAsync(store => store.SaveAsync(ada, CancellationToken.None)));
	}

	[Theory] // the key rule for both: a trailing space is one entry on SQL Server/MySQL and two elsewhere
	[InlineData("bk", "")]
	[InlineData("bk", " ")]
	[InlineData("bk", "tenant ")]
	[InlineData("bk", "clé")]
	[InlineData("b k", null)]
	[InlineData("bk ", null)]
	public async Task KeyOrScope_OutsideTheKeyRule_IsRefused(string key, string? scope)
	{
		await Assert.ThrowsAnyAsync<ArgumentException>(async () => await FindAsync(key, scope));
		await Assert.ThrowsAnyAsync<ArgumentException>(async () => await WithStoreAsync(store =>
			store.SaveAsync(Entry(key, TimeSpan.FromHours(1)) with { Scope = scope }, CancellationToken.None)));
		Assert.Empty(await KeysAsync());
	}

	private async Task<IdempotencyEntry?> FindAsync(
		string key,
		string? scope = null,
		string requestName = "Shop.PayInvoice") =>
		await WithStoreAsync(store => store.FindAsync(key, requestName, scope, CancellationToken.None));

	private IdempotencyEntry Entry(string key, TimeSpan lifetime) => new()
	{
		Key = key,
		RequestName = "Shop.PayInvoice",
		StatusCode = 201,
		ResponseJson = "\"receipt\"",
		CreatedOn = _clock.GetUtcNow().UtcDateTime,
		ExpiresOn = _clock.GetUtcNow().UtcDateTime + lifetime,
	};

	private async Task<T> WithStoreAsync<T>(Func<IIdempotencyStore, ValueTask<T>> action)
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		return await action(scope.ServiceProvider.GetRequiredService<IIdempotencyStore>());
	}

	private async Task WithStoreAsync(Func<IIdempotencyStore, ValueTask> action)
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		await action(scope.ServiceProvider.GetRequiredService<IIdempotencyStore>());
	}

	private async Task<Result<string>> SendAsync(PayInvoice request)
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IMediator>()
			.SendAsync<PayInvoice, Result<string>>(request);
	}

	private async Task<long> CountAsync()
	{
		await using SqliteCommand count = _keepAlive.CreateCommand();
		count.CommandText = $"SELECT COUNT(*) FROM \"{IdempotencyTableScripts.TableName}\"";
		return Convert.ToInt64(await count.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
	}

	private async Task<List<string>> KeysAsync()
	{
		await using SqliteCommand select = _keepAlive.CreateCommand();
		select.CommandText =
			$"SELECT \"IdempotencyKey\" FROM \"{IdempotencyTableScripts.TableName}\" ORDER BY \"IdempotencyKey\"";
		List<string> keys = [];
		await using SqliteDataReader reader = await select.ExecuteReaderAsync();
		while (await reader.ReadAsync())
		{
			keys.Add(reader.GetString(0));
		}

		return keys;
	}
}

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
			&& context.CommandText.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase))
		{
			await action();
		}
	}
}

public sealed class InvoiceRuns
{
	private int _count;

	public int Count => Volatile.Read(ref _count);

	public int Next() => Interlocked.Increment(ref _count);
}

public sealed class PayInvoiceHandler(InvoiceRuns runs) : IRequestHandler<PayInvoice, Result<string>>
{
	public ValueTask<Result<string>> HandleAsync(
		PayInvoice request,
		CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(Result.Created($"receipt {runs.Next()}"));
}
