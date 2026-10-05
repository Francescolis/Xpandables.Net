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
namespace System.Data.Tests;

/// <summary>
/// Building a multi-row insert costs the statement and its parameters: no array growth, no closure and no second copy
/// of the text per value.
/// </summary>
public sealed class InsertBuildingTests
{
	private static RowItem[] Items(int count) =>
		[.. Enumerable.Range(0, count).Select(i => new RowItem { Id = Guid.CreateVersion7(), Count = i, Amount = i, When = DateTime.UtcNow, Name = "n" })];

	[Fact]
	public void A_batch_insert_costs_its_parameters()
	{
		var builder = new MsDataSqlBuilder();
		RowItem[] items = Items(100);
		_ = builder.BuildInsertBatch(items);

		long before = GC.GetAllocatedBytesForCurrentThread();
		SqlQueryResult insert = builder.BuildInsertBatch(items);
		long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

		Assert.Equal(500, insert.Parameters.Count);

		// Per value: its box, its parameter (88 bytes in the list), its placeholder in the text; the rest is the statement.
		Assert.InRange(allocated / insert.Parameters.Count, 1, 320);
	}

	[Fact]
	public void Parameters_past_the_first_thousands_are_named_in_order()
	{
		SqlQueryResult insert = new PostgreDataSqlBuilder().BuildInsertBatch(Items(1000));

		Assert.Equal(5000, insert.Parameters.Count);
		Assert.Equal("p4095", insert.Parameters[4095].Name);
		Assert.Equal("p4999", insert.Parameters[4999].Name);
		Assert.Contains("(@p4995, @p4996, @p4997, @p4998, @p4999)", insert.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void A_batch_insert_names_its_parameters_in_order()
	{
		SqlQueryResult insert = new MsDataSqlBuilder().BuildInsertBatch(Items(3));

		Assert.Equal(Enumerable.Range(0, 15).Select(i => $"p{i}"), insert.Parameters.Select(parameter => parameter.Name));
		Assert.Contains("(@p0, @p1, @p2, @p3, @p4)", insert.Sql, StringComparison.Ordinal);
		Assert.Contains("(@p10, @p11, @p12, @p13, @p14)", insert.Sql, StringComparison.Ordinal);
	}
}
