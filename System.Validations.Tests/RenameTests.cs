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
using System.ComponentModel.DataAnnotations;

namespace System.Validations.Tests;

/// <summary>GeneratedValidation.Rename keeps the results whose names it does not change.</summary>
public sealed class RenameTests
{
	[Fact]
	public void NullErrors_GiveAnEmptyCollection() =>
		Assert.Empty(GeneratedValidation.Rename(null, static name => name));

	[Fact]
	public void UnmappedNames_KeepTheSameInstance()
	{
		ValidationResult unchanged = new("invalid", ["Carrier"]);
		ValidationResult renamed = new("invalid", ["Weight", "Carrier"]);

		ValidationResult[] results = [.. GeneratedValidation.Rename([unchanged, renamed], static name => name == "Weight" ? "$.weight_kg" : name)];

		Assert.Same(unchanged, results[0]);
		Assert.NotSame(renamed, results[1]);
		Assert.Equal(["$.weight_kg", "Carrier"], results[1].MemberNames);
		Assert.Equal("invalid", results[1].ErrorMessage);
	}
}
