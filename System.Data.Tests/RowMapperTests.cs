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
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;
using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>
/// A row mapper is resolved once for a reader's result set and maps each row as <see cref="IDataSqlMapper.MapToResult{TData, TResult}(IDataQuery{TData, TResult}, DbDataReader)"/>
/// does; the repository maps the rows of a query through it.
/// </summary>
public sealed class RowMapperTests
{
	private static readonly Guid First = Guid.CreateVersion7();
	private static readonly DateTime When = new(2026, 10, 5, 12, 0, 0, DateTimeKind.Utc);
	private readonly DataSqlMapper _mapper = new();

	private static FakeRowReader Reader(int rows) => new(
		["Id", "Count", "Amount", "When", "Name"],
		[typeof(Guid), typeof(int), typeof(decimal), typeof(DateTime), typeof(string)],
		[.. Enumerable.Range(0, rows).Select(i => new object?[] { i == 0 ? First : Guid.CreateVersion7(), i, i + 0.5m, When, i % 2 == 0 ? "even" : null })]);

	private static string Shout(string? name) => (name ?? "none").ToUpperInvariant();

	[Fact]
	public void A_row_mapper_maps_each_row_as_MapToResult()
	{
		AssertSame(DataQuery.For<RowItem>().Build(), item => (item.Id, item.Count, item.Amount, item.When, item.Name));
		AssertSame(DataQuery.For<RowItem>().Select(i => i.Count), count => count);
		AssertSame(DataQuery.For<RowItem>().Select(i => Shout(i.Name)), name => name);

		void AssertSame<TResult, TKey>(DataQuery<RowItem, TResult> query, Func<TResult, TKey> key)
		{
			using FakeRowReader expected = Reader(3);
			using FakeRowReader actual = Reader(3);
			Func<DbDataReader, TResult> map = _mapper.CreateRowMapper(query, actual, projectionLayout: null);

			// Same rows: the generated ids of rows 1 and 2 differ between the two readers, the rest is equal.
			var mapped = new List<TKey>();
			var reference = new List<TKey>();
			while (expected.Read() && actual.Read())
			{
				reference.Add(key(_mapper.MapToResult(query, expected)));
				mapped.Add(key(map(actual)));
			}

			Assert.Equal(reference[0], mapped[0]);
			Assert.Equal(3, mapped.Count);
		}
	}

	[Fact]
	public void A_row_mapper_resolves_the_reader_once()
	{
		AssertResolvedOnce(DataQuery.For<RowItem>().Build());
		AssertResolvedOnce(DataQuery.For<RowItem>().Select(i => new RowSummary(i.Id, i.Amount)));
		AssertResolvedOnce(DataQuery.For<RowItem>().Select(i => i.Count));

		void AssertResolvedOnce<TResult>(DataQuery<RowItem, TResult> query)
		{
			using FakeRowReader reader = Reader(100);
			Func<DbDataReader, TResult> map = _mapper.CreateRowMapper(query, reader, projectionLayout: null);
			int resolved = reader.NameReads;

			while (reader.Read())
			{
				_ = map(reader);
			}

			Assert.Equal(resolved, reader.NameReads);
		}
	}

	private sealed record RowSummary(Guid Id, decimal Amount);

	[Fact]
	public void A_row_mapper_allocates_the_records_only()
	{
		using FakeRowReader reader = Reader(1001);
		Func<DbDataReader, RowItem> map = _mapper.CreateRowMapper(DataQuery.For<RowItem>().Build(), reader, projectionLayout: null);
		Assert.True(reader.Read());
		_ = map(reader);

		long records = GC.GetAllocatedBytesForCurrentThread();
		for (int i = 0; i < 1000; i++)
		{
			_ = new RowItem();
		}

		records = GC.GetAllocatedBytesForCurrentThread() - records;
		long before = GC.GetAllocatedBytesForCurrentThread();
		while (reader.Read())
		{
			_ = map(reader);
		}

		Assert.Equal(records, GC.GetAllocatedBytesForCurrentThread() - before);
	}

	[Fact]
	public async Task The_repository_resolves_one_row_mapper_per_query()
	{
		await using SqliteDb db = await RowsAsync();
		var mapper = new CountingMapper(withRowMapper: true);
		using var repository = new DataRepository<RowWidget>(db.Scope, new DataSqlServiceAccessor(db.Builder, mapper));

		Assert.Equal(3, await repository.QueryAsync(DataQuery.For<RowWidget>().Build()).CountAsync());
		Assert.Equal(1, mapper.RowMappers);
		Assert.Equal(0, mapper.Rows);
	}

	[Fact]
	public async Task A_mapper_without_a_row_mapper_maps_every_row()
	{
		await using SqliteDb db = await RowsAsync();
		var mapper = new PerRowMapper();
		using var repository = new DataRepository<RowWidget>(db.Scope, new DataSqlServiceAccessor(db.Builder, mapper));

		List<string> names = await repository.QueryAsync(DataQuery.For<RowWidget>().Select(w => w.Name)).ToListAsync();

		Assert.Equal(["a", "b", "c"], names);
		Assert.Equal(3, mapper.Rows);
	}

	[Fact]
	public async Task Raw_queries_map_through_a_row_mapper()
	{
		await using SqliteDb db = await RowsAsync();
		var mapper = new CountingMapper(withRowMapper: true);
		using var repository = new DataRepository<RowWidget>(db.Scope, new DataSqlServiceAccessor(db.Builder, mapper));

		List<RowWidget> rows = await repository.QueryRawAsync<RowWidget>("SELECT Id, Name FROM RowWidgets ORDER BY Id").ToListAsync();

		Assert.Equal(["a", "b", "c"], rows.Select(row => row.Name));
		Assert.Equal(1, mapper.RowMappers);
		Assert.Equal(0, mapper.Rows);
	}

	private static async Task<SqliteDb> RowsAsync()
	{
		SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE RowWidgets (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)");
		_ = await db.ExecuteAsync("INSERT INTO RowWidgets (Id, Name) VALUES (1, 'a'), (2, 'b'), (3, 'c')");
		return db;
	}

	/// <summary>A mapper written before row mappers: it maps one row at a time and relies on the default row mapper.</summary>
	private sealed class PerRowMapper : IDataSqlMapper
	{
		private readonly DataSqlMapper _inner = new();

		public int Rows { get; private set; }

		public TResult MapToResult<TResult>(DbDataReader reader)
		{
			Rows++;
			return _inner.MapToResult<TResult>(reader);
		}

		public TResult MapToScalar<TResult>(DbDataReader reader) => _inner.MapToScalar<TResult>(reader);

		public TResult MapToResult<TData, TResult>(IDataQuery<TData, TResult> query, DbDataReader reader)
			where TData : class
		{
			Rows++;
			return _inner.MapToResult(query, reader);
		}
	}

	/// <summary>A mapper that counts the row mappers the repository asks for and the rows it maps one at a time.</summary>
	private sealed class CountingMapper(bool withRowMapper) : IDataSqlMapper
	{
		private readonly DataSqlMapper _inner = new();

		public int Rows { get; private set; }

		public int RowMappers { get; private set; }

		public TResult MapToResult<TResult>(DbDataReader reader)
		{
			Rows++;
			return _inner.MapToResult<TResult>(reader);
		}

		public TResult MapToScalar<TResult>(DbDataReader reader) => _inner.MapToScalar<TResult>(reader);

		public TResult MapToResult<TData, TResult>(IDataQuery<TData, TResult> query, DbDataReader reader)
			where TData : class
		{
			Rows++;
			return _inner.MapToResult(query, reader);
		}

		public TResult MapToResult<TData, TResult>(IDataQuery<TData, TResult> query, DbDataReader reader, IReadOnlyList<int>? projectionLayout)
			where TData : class
		{
			Rows++;
			return _inner.MapToResult(query, reader, projectionLayout);
		}

		public Func<DbDataReader, TResult> CreateRowMapper<TData, TResult>(IDataQuery<TData, TResult> query, DbDataReader reader, IReadOnlyList<int>? projectionLayout)
			where TData : class
		{
			if (!withRowMapper)
			{
				return row => MapToResult(query, row, projectionLayout);
			}

			RowMappers++;
			return _inner.CreateRowMapper(query, reader, projectionLayout);
		}

		public Func<DbDataReader, TResult> CreateRowMapper<TResult>(DbDataReader reader)
		{
			if (!withRowMapper)
			{
				return MapToResult<TResult>;
			}

			RowMappers++;
			return _inner.CreateRowMapper<TResult>(reader);
		}
	}
}

[DataRecord]
public sealed class RowItem
{
	public Guid Id { get; set; }

	public int Count { get; set; }

	public decimal Amount { get; set; }

	public DateTime When { get; set; }

	public string? Name { get; set; }
}

[Table("RowWidgets")]
[DataRecord]
public sealed class RowWidget
{
	public int Id { get; set; }

	public string Name { get; set; } = "";
}
