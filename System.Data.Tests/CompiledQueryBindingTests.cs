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

namespace System.Data.Tests;

/// <summary>
/// Executing a compiled query binds its prepared statements: an existence test is an <c>EXISTS</c>, and a bound
/// statement costs its parameters and little else.
/// </summary>
public sealed class CompiledQueryBindingTests
{
	private static readonly CompiledDataQuery<RowWidget, string, RowWidget> ByName =
		DataQuery.Compile<RowWidget, string, RowWidget>(args => DataQuery.For<RowWidget>().Where(w => w.Name == args.Value).Build());

	private static readonly CompiledDataQuery<RowItem, int, RowItem> ByCount =
		DataQuery.Compile<RowItem, int, RowItem>(args => DataQuery.For<RowItem>().Where(i => i.Count == args.Value).Build());

	[Fact]
	public async Task An_existence_test_of_a_compiled_query_is_an_exists()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE RowWidgets (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)");
		_ = await db.ExecuteAsync("INSERT INTO RowWidgets (Id, Name) VALUES (1, 'a'), (2, 'b')");
		var interceptor = new LastCommand();
		DataRepository<RowWidget> widgets = db.Repository<RowWidget>(interceptor);

		Assert.True(await widgets.ExistsAsync(ByName.Bind("b")));
		Assert.Contains("EXISTS", interceptor.Text, StringComparison.Ordinal);
		Assert.False(await widgets.ExistsAsync(ByName.Bind("z")));
	}

	[Fact]
	public void Binding_a_prepared_statement_allocates_the_bound_statement_only()
	{
		var builder = new MsDataSqlBuilder();
		ByCount.Prepare(builder);
		_ = ByCount.Bind(1).BuildSelect(builder);

		long before = GC.GetAllocatedBytesForCurrentThread();
		_ = ByCount.Bind(2).BuildSelect(builder);
		long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

		// The argument array and its boxed value, the bound query, the parameter array: about 250 bytes on 64 bits.
		Assert.InRange(allocated, 1, 320);
	}

	private sealed class LastCommand : DataCommandInterceptor
	{
		public string Text { get; private set; } = "";

		public override ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			Text = context.CommandText;
			return default;
		}
	}
}
