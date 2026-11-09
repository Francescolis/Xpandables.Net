using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.DependencyInjection;

namespace System.Validations.Tests;

/// <summary>The message provider replaces the framework's messages of attributes that have none of their own.</summary>
public sealed class GeneratedValidationMessageTests
{
	private sealed class French : IValidationMessageProvider
	{
		public string? GetMessage(ValidationAttribute attribute, ValidationContext context) => attribute switch
		{
			RangeAttribute range => $"Le champ {context.DisplayName} doit être compris entre {range.Minimum} et {range.Maximum}.",
			RequiredAttribute => $"Le champ {context.DisplayName} est requis.",
			_ => null,
		};
	}

	[Fact]
	public void AttributeWithoutMessage_UsesTheProvider()
	{
		using ServiceProvider services = new ServiceCollection().AddSingleton<IValidationMessageProvider, French>().BuildServiceProvider();
		ICollection<ValidationResult>? errors = null;

		GeneratedValidation.Validate(500, GeneratedValidation.CreateContext(new object(), "PageSize", "PageSize", services), [new RangeAttribute(1, 100)], ref errors);

		ValidationResult error = Assert.Single(errors!);
		Assert.Equal("Le champ PageSize doit être compris entre 1 et 100.", error.ErrorMessage);
		Assert.Equal(["PageSize"], error.MemberNames);
	}

	[Fact]
	public void AttributeWithItsOwnMessage_KeepsIt()
	{
		using ServiceProvider services = new ServiceCollection().AddSingleton<IValidationMessageProvider, French>().BuildServiceProvider();
		ICollection<ValidationResult>? errors = null;

		GeneratedValidation.Validate(500, GeneratedValidation.CreateContext(new object(), "PageSize", "PageSize", services), [new RangeAttribute(1, 100) { ErrorMessage = "Trop grand." }], ref errors);

		Assert.Equal("Trop grand.", Assert.Single(errors!).ErrorMessage);
	}

	[Fact]
	public void WithoutAProvider_TheFrameworkMessageStays()
	{
		ICollection<ValidationResult>? errors = null;

		GeneratedValidation.Validate(null, GeneratedValidation.CreateContext(new object(), "Name", "Name", services: null), [new RequiredAttribute()], ref errors);

		Assert.Equal("The Name field is required.", Assert.Single(errors!).ErrorMessage);
	}
}
