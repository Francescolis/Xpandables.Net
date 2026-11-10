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
using System.Data.Tests.Support;

using Microsoft.Data.Sqlite;

namespace System.Data.Tests;

/// <summary>A raw query reads one result set: a second one, or an output parameter, fails instead of being lost.</summary>
public sealed class RawSqlResultSetTests
{
	[DataRecord]
	public sealed record Number(long Value);

	[Fact]
	public async Task TrailingResultSet_Throws()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
		{
			await foreach (Number _ in fixture.Repository.QueryRawAsync<Number>("SELECT 1 AS Value; SELECT 2 AS Value"))
			{
			}
		});

		Assert.Contains("QueryMultipleAsync", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task EarlyBreak_DoesNotCheckTheTrailingSets()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();

		await foreach (Number number in fixture.Repository.QueryRawAsync<Number>("SELECT 1 AS Value; SELECT 2 AS Value"))
		{
			Assert.Equal(1, number.Value);
			break;
		}
	}

	[Fact]
	public async Task TrailingStatementWithoutColumns_IsNotAResultSet()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();

		List<Number> rows = [];
		await foreach (Number number in fixture.Repository.QueryRawAsync<Number>("SELECT 1 AS Value; CREATE TABLE T (Id INTEGER)"))
		{
			rows.Add(number);
		}

		Assert.Single(rows);
	}

	[Fact]
	public void OutputParameter_IsRefused() =>
		Assert.Throws<ArgumentException>(() => SqliteRepositoryFixture.Unopened().QueryRawAsync<Number>(
			"SELECT 1 AS Value",
			[new SqlParameter { Name = "o", Direction = ParameterDirection.Output, Type = typeof(int) }]));

	[Fact]
	public void Procedure_OnSqlite_IsNotSupported() =>
		Assert.Throws<NotSupportedException>(() => SqliteRepositoryFixture.Unopened().QueryRawAsync<Number>(DataCommand.Procedure("p")));
}

/// <summary>A SQLite in-memory repository of <see cref="RawSqlResultSetTests.Number"/>.</summary>
public sealed class SqliteRepositoryFixture : IAsyncDisposable
{
	private readonly SqliteDb _db;

	private SqliteRepositoryFixture(SqliteDb db, IDataCommandInterceptor? interceptor)
	{
		_db = db;
		Repository = db.Repository<RawSqlResultSetTests.Number>(interceptor);
	}

	public DataRepository<RawSqlResultSetTests.Number> Repository { get; }

	public static async Task<SqliteRepositoryFixture> CreateAsync(IDataCommandInterceptor? interceptor = null) =>
		new(await SqliteDb.CreateAsync(), interceptor);

	/// <summary>A repository whose connection is never opened: for calls that fail before they reach the database.</summary>
	public static DataRepository<RawSqlResultSetTests.Number> Unopened() =>
		new(new DataConnectionScope(new SqliteConnection("Data Source=:memory:"), SqlDialect.SQLite),
			new DataSqlServiceAccessor(new LiteDataSqlBuilder(), new DataSqlMapper()));

	public ValueTask DisposeAsync() => _db.DisposeAsync();
}
