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
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;

namespace System.Validations.Tests;

/// <summary>The generated validator names a [JsonPropertyName] member by its JSON path, which no naming policy converts.</summary>
public sealed class JsonMemberNameTests
{
	[Fact]
	public void AttributeErrors_NameAJsonNamedMemberByItsJsonPath()
	{
		IReadOnlyCollection<ValidationResult> results = Validator().Validate(new Shipment());

		Assert.Equal(["$.tracking_ref", "Carrier"], results.SelectMany(static result => result.MemberNames));
	}

	[Fact]
	public void ValidatableObjectResults_AreRenamedToo()
	{
		IReadOnlyCollection<ValidationResult> results = Validator().Validate(new Shipment { Reference = "R1", Carrier = "C", Weight = -1 });

		Assert.Equal(["$.weight_kg", "$.tracking_ref"], Assert.Single(results).MemberNames);
	}

	private static IValidator Validator()
	{
		ServiceProvider provider = new ServiceCollection().AddXSystemValidationsTestsValidators().BuildServiceProvider();
		return provider.CreateScope().ServiceProvider.GetRequiredService<IValidatorProvider>().GetRequiredValidator(typeof(Shipment));
	}

	public sealed class Shipment : IRequiresValidation, IValidatableObject
	{
		[Required, JsonPropertyName("tracking_ref")] public string? Reference { get; set; }

		[Required] public string? Carrier { get; set; }

		[JsonPropertyName("weight_kg")] public decimal Weight { get; set; }

		public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
		{
			if (Weight < 0)
			{
				yield return new ValidationResult("The weight must be positive.", [nameof(Weight), nameof(Reference)]);
			}
		}
	}
}
