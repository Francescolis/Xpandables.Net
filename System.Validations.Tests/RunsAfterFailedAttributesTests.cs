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

using Microsoft.Extensions.DependencyInjection;

namespace System.Validations.Tests;

/// <summary>A custom validator runs once the attribute rules pass, unless it is marked [RunsAfterFailedAttributes].</summary>
public sealed class RunsAfterFailedAttributesTests
{
	[Fact] // defect: a custom validator ran after [Required] failed, on the missing member
	public void CustomValidator_DoesNotRun_WhenTheAttributesFailed()
	{
		using ServiceProvider provider = new ServiceCollection().AddXSystemValidationsTestsValidators().BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();
		IValidator validator = scope.ServiceProvider.GetRequiredService<IValidatorProvider>().GetRequiredValidator(typeof(Signup));

		IReadOnlyCollection<ValidationResult> invalid = validator.Validate(new Signup { Email = null });
		IReadOnlyCollection<ValidationResult> valid = validator.Validate(new Signup { Email = "taken@example.org" });

		Assert.Equal(2, invalid.Count);
		Assert.Contains(invalid, static r => r.ErrorMessage == "The Email field is required.");
		Assert.Contains(invalid, static r => r.ErrorMessage == "audited");
		Assert.DoesNotContain(invalid, static r => r.ErrorMessage == "The rule ran on a missing email.");
		Assert.Equal(2, valid.Count);
		Assert.Contains(valid, static r => r.ErrorMessage == "The email is taken.");
		Assert.Contains(valid, static r => r.ErrorMessage == "audited");
	}

	[Fact]
	public async Task Parallel_CustomValidator_DoesNotRun_WhenTheAttributesFailed()
	{
		using ServiceProvider provider = new ServiceCollection().AddXSystemValidationsTestsValidators().BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();
		CompositeValidator<Signup> composite = new(scope.ServiceProvider.GetServices<IValidator<Signup>>(), enableParallelValidation: true);

		IReadOnlyCollection<ValidationResult> invalid = await composite.ValidateAsync(new Signup { Email = null });
		IReadOnlyCollection<ValidationResult> valid = await composite.ValidateAsync(new Signup { Email = "taken@example.org" });

		Assert.Equal(2, invalid.Count);
		Assert.Equal("The Email field is required.", invalid.First().ErrorMessage);
		Assert.DoesNotContain(invalid, static r => r.ErrorMessage == "The rule ran on a missing email.");
		Assert.Equal(2, valid.Count);
	}

	public sealed class Signup : IRequiresValidation
	{
		[Required] public string? Email { get; set; }
	}

	public sealed class SignupRules : Validator<Signup>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(Signup instance) =>
			instance.Email is null ? [new ValidationResult("The rule ran on a missing email.")]
			: instance.Email == "taken@example.org" ? [new ValidationResult("The email is taken.", [nameof(Signup.Email)])]
			: [];
	}

	[RunsAfterFailedAttributes]
	public sealed class SignupAudit : Validator<Signup>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(Signup instance) => [new ValidationResult("audited")];
	}
}
