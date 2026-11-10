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
using System.Data.Common;
using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary><see cref="SqlParameter.Configure"/> runs on the provider's parameter after the binder's own settings.</summary>
public sealed class SqlParameterConfigureTests
{
	[Fact]
	public async Task Configure_RunsAfterTheBindersOwnSettings()
	{
		// ponytail: the public API cannot read Size back from the command, so only the DbType seen by the action is asserted.
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE Dummy (Id INTEGER)");
		DbType? seen = null;
		int calls = 0;

		List<int> rows = await db.Repository<RowWidget>().QueryRawAsync<int>(
			"SELECT @p AS Value",
			static reader => reader.GetInt32(0),
			[new SqlParameter
			{
				Name = "p",
				Value = 3,
				Configure = (DbParameter parameter) =>
				{
					calls++;
					seen = parameter.DbType;
					parameter.Size = 42;
				}
			}]).ToListAsync();

		Assert.Equal(DbType.Int32, seen);
		Assert.Equal(1, calls);
		Assert.Equal([3], rows);
	}
}
