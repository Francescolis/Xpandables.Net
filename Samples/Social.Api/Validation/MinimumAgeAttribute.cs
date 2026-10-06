using System.ComponentModel.DataAnnotations;

namespace Social.Api.Validation;

/// <summary>The date is a birth date at least <see cref="Years"/> years before today, by the API's
/// <see cref="TimeProvider"/>.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class MinimumAgeAttribute(int years) : ValidationAttribute
{
	public int Years { get; } = years;

	protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
	{
		if (value is not DateOnly birthDate)
		{
			return ValidationResult.Success;
		}

		TimeProvider clock = validationContext.GetService(typeof(TimeProvider)) as TimeProvider ?? TimeProvider.System;
		DateOnly today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
		return birthDate.AddYears(Years) <= today
			? ValidationResult.Success
			: new ValidationResult(
				$"Must be at least {Years} years old.",
				validationContext.MemberName is { } member ? [member] : null);
	}
}
