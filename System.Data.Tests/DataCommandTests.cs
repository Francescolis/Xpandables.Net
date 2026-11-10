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

/// <summary>A hand-written command is checked when it is created.</summary>
public sealed class DataCommandTests
{
	[Theory]
	[InlineData("")]
	[InlineData("  ")]
	public void Empty_Throws(string text)
	{
		_ = Assert.Throws<ArgumentException>(() => DataCommand.Text(text));
		_ = Assert.Throws<ArgumentException>(() => DataCommand.Procedure(text));
	}

	[Fact]
	public void DuplicateNames_IgnoringPrefixAndCase_Throw() =>
		Assert.Throws<ArgumentException>(() => DataCommand.Procedure("p",
			new SqlParameter { Name = "@Total", Value = 1 },
			new SqlParameter { Name = "total", Value = 2 }));

	[Fact]
	public void TwoReturnValues_Throw() =>
		Assert.Throws<ArgumentException>(() => DataCommand.Procedure("p",
			new SqlParameter { Name = "a", Direction = ParameterDirection.ReturnValue, Type = typeof(int) },
			new SqlParameter { Name = "b", Direction = ParameterDirection.ReturnValue, Type = typeof(int) }));

	[Fact]
	public void OutputWithoutType_Throws() =>
		Assert.Throws<ArgumentException>(() => DataCommand.Procedure("p",
			new SqlParameter { Name = "total", Direction = ParameterDirection.Output }));

	[Fact]
	public void InputOutputWithAValue_NeedsNoType()
	{
		DataCommand command = DataCommand.Procedure("dbo.P", new SqlParameter { Name = "n", Value = 3, Direction = ParameterDirection.InputOutput });

		Assert.Equal(CommandType.StoredProcedure, command.CommandType);
		Assert.Equal("dbo.P", command.CommandText);
	}

	[Fact]
	public void Text_KeepsItsParameters()
	{
		DataCommand command = DataCommand.Text("SELECT @a", new SqlParameter { Name = "a", Value = 1 });

		Assert.Equal(CommandType.Text, command.CommandType);
		_ = Assert.Single(command.Parameters);
	}
}
