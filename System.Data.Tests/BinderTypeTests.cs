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

/// <summary>The DbType a parameter gets from its value when it declares none.</summary>
public sealed class BinderTypeTests
{
	private static DbType Bound(object? value)
	{
		using var command = new FakeDbCommand();
		new SqlQueryResult("SELECT 1", [new SqlParameter { Name = "p0", Value = value }]).ApplyParameters(command, SqlDialect.SqlServer);
		return command.Parameters[0].DbType;
	}

	[Fact]
	public void A_null_given_as_DBNull_is_an_object() => Assert.Equal(DbType.Object, Bound(DBNull.Value));

	[Fact]
	public void A_data_value_is_typed_as_its_primitive()
	{
		Assert.Equal(DbType.Int32, Bound(new CustomerKey(7)));
		Assert.Equal(DbType.String, Bound(new GradeNote("b")));
	}

	[Fact]
	public void A_value_is_typed_as_its_type()
	{
		Assert.Equal(DbType.Guid, Bound(Guid.CreateVersion7()));
		Assert.Equal(DbType.Int32, Bound(DayOfWeek.Friday));
	}
}
