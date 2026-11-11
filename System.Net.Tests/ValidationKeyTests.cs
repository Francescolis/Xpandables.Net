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
using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Results;
using System.Text.Json;

namespace System.Net.Tests;

/// <summary>Validation error keys are the JSON names the client sent.</summary>
public sealed class ValidationKeyTests
{
	[Theory] // defect: keys were CLR names
	[InlineData("Name", "name")]
	[InlineData("BirthDate", "birthDate")]
	[InlineData("Address.Street", "address.street")]
	[InlineData("Lines[0].Quantity", "lines[0].quantity")]
	[InlineData("Lines[0][1]", "lines[0][1]")]
	[InlineData("$.order_reference", "order_reference")]
	[InlineData("$", "$")]
	[InlineData(".Name", ".name")]
	[InlineData("Name.", "name.")]
	[InlineData("a..b", "a..b")]
	[InlineData("Lines[", "lines[")]
	[InlineData("Lines[0", "lines[0")]
	[InlineData("Lines[0]Q", "lines[0]q")]
	[InlineData("$[0]", "$[0]")]
	[InlineData("$.", "$.")]
	public void Keys_AreJsonNames_CamelCaseByDefault(string member, string key)
	{
		ElementEntry entry = Assert.Single(new ValidationResult("invalid", [member]).ToElementCollection());

		Assert.Equal(key, entry.Key);
	}

	[Fact]
	public void Keys_FollowTheGivenPolicy()
	{
		ElementCollection errors = new[] { new ValidationResult("invalid", ["BirthDate", "Lines[2].UnitPrice"]) }
			.ToElementCollection(JsonNamingPolicy.SnakeCaseLower);

		Assert.Equal(["birth_date", "lines[2].unit_price"], errors.Select(static entry => entry.Key));
	}

	[Fact] // a [JsonPropertyName] name, written as a JSON path by the generated validator, is not converted again
	public void JsonPath_IsNotConverted()
	{
		ElementEntry entry = Assert.Single(new ValidationResult("invalid", ["$.FirstName"]).ToElementCollection(JsonNamingPolicy.SnakeCaseLower));

		Assert.Equal("FirstName", entry.Key);
	}

	[Fact]
	public void ToResult_UsesThePolicy()
	{
		Result result = new[] { new ValidationResult("required", ["CustomerName"]) }.ToResult(JsonNamingPolicy.KebabCaseLower);

		Assert.True(result.Errors.ContainsKey("customer-name"));
	}
}
