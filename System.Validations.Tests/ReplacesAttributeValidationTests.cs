using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.DependencyInjection;

namespace System.Validations.Tests;

/// <summary>
/// A real build (TreatWarningsAsErrors, all analyzers) of a validator that replaces the generated attribute validator:
/// the unregistered generated class raises nothing, and only the validator reports.
/// </summary>
public sealed class ReplacesAttributeValidationTests
{
	[Fact]
	public void ReplacingValidator_IsTheOnlyOneThatReports()
	{
		using ServiceProvider provider = new ServiceCollection().AddXSystemValidationsTestsValidators().BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();

		IReadOnlyCollection<ValidationResult> results = scope.ServiceProvider.GetRequiredService<IValidatorProvider>()
			.GetRequiredValidator(typeof(Replaced)).Validate(new Replaced { Name = null });

		ValidationResult result = Assert.Single(results);
		Assert.Equal("Name is required by the validator.", result.ErrorMessage);
	}

	public sealed class Replaced : IRequiresValidation
	{
		[Required] public string? Name { get; set; }
	}

	[ReplacesAttributeValidation]
	public sealed class ReplacedRules : Validator<Replaced>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(Replaced instance) =>
			string.IsNullOrEmpty(instance.Name) ? [new ValidationResult("Name is required by the validator.", [nameof(Replaced.Name)])] : [];
	}
}
