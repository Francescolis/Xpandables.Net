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
using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>
/// A null value an insert or an update writes is the <c>NULL</c> literal: it binds no parameter.
/// </summary>
public sealed class NullValueTests
{
	public static TheoryData<string> Dialects => ["Ms", "Postgre", "My", "Lite", "Oracle"];

	private static DataSqlBuilder Builder(string dialect) => dialect switch
	{
		"Ms" => new MsDataSqlBuilder(),
		"Postgre" => new PostgreDataSqlBuilder(),
		"My" => new MyDataSqlBuilder(),
		"Lite" => new LiteDataSqlBuilder(),
		_ => new OracleDataSqlBuilder(),
	};

	private static RowItem Item(string? name) => new() { Id = Guid.CreateVersion7(), Count = 1, Amount = 2m, When = DateTime.UtcNow, Name = name };

	[Theory]
	[MemberData(nameof(Dialects))]
	public void An_insert_writes_a_null_column_as_NULL(string dialect)
	{
		SqlQueryResult insert = Builder(dialect).BuildInsert(Item(null));

		Assert.Equal(4, insert.Parameters.Count);
		Assert.DoesNotContain(insert.Parameters, parameter => parameter.Value is null);
		Assert.Contains("NULL", insert.Sql, StringComparison.Ordinal);
	}

	[Theory]
	[MemberData(nameof(Dialects))]
	public void A_batch_of_null_and_present_values_numbers_its_parameters_in_order(string dialect)
	{
		SqlQueryResult insert = Builder(dialect).BuildInsertBatch([Item("a"), Item(null), Item("c")]);

		Assert.Equal(14, insert.Parameters.Count);
		Assert.Equal(Enumerable.Range(0, 14).Select(i => $"p{i}"), insert.Parameters.Select(parameter => parameter.Name));
		Assert.Equal(["a", "c"], insert.Parameters.Select(parameter => parameter.Value).OfType<string>());
	}

	[Theory]
	[MemberData(nameof(Dialects))]
	public void An_update_writes_a_null_value_as_NULL(string dialect)
	{
		DataSqlBuilder builder = Builder(dialect);
		RowItem item = Item(null);

		SqlQueryResult byKey = builder.BuildUpdateByKey(item);
		SqlQueryResult byUpdater = builder.BuildUpdate(
			DataQuery.For<RowItem>().Where(i => i.Count == 1).Build(),
			DataUpdater.For<RowItem>().SetProperty(i => i.Name, (string?)null));

		Assert.DoesNotContain(byKey.Parameters, parameter => parameter.Value is null);
		Assert.Contains(builder.QuoteIdentifier(nameof(RowItem.Name)) + " = NULL", byKey.Sql, StringComparison.Ordinal);
		Assert.Single(byUpdater.Parameters);
		Assert.Contains(builder.QuoteIdentifier(nameof(RowItem.Name)) + " = NULL", byUpdater.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Nulls_written_as_NULL_are_read_back_as_nulls()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NULL, Score INTEGER NULL)");
		DataRepository<NullableNote> notes = db.Repository<NullableNote>();

		_ = await notes.InsertAsync([new NullableNote { Id = 1, Text = null, Score = 3 }, new NullableNote { Id = 2, Text = "b", Score = null }]);
		NullableNote first = await notes.QuerySingleAsync(DataQuery.For<NullableNote>().Where(n => n.Id == 1).Build());
		first.Score = null;
		await notes.UpdateAsync(first);

		List<NullableNote> rows = await notes.QueryAsync(DataQuery.For<NullableNote>().OrderBy(n => n.Id).Build()).ToListAsync();
		Assert.Equal([(1, (string?)null, (int?)null), (2, "b", null)], rows.Select(n => (n.Id, n.Text, n.Score)));
	}
}

[Table("Notes")]
[DataRecord]
public sealed class NullableNote
{
	public int Id { get; set; }

	public string? Text { get; set; }

	public int? Score { get; set; }
}
