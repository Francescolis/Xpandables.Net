using System.ComponentModel.DataAnnotations;
using System.Globalization;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

using Social.Api.Validation;

namespace Social.Api.Tests;

public sealed class MinimumAgeTests
{
	[Theory]
	[InlineData("2008-10-06", true)]
	[InlineData("2008-10-07", false)]
	public void Age_IsReadFromTheApiClock(string birthDate, bool valid)
	{
		var clock = new FakeTimeProvider(new DateTimeOffset(2026, 10, 6, 23, 0, 0, TimeSpan.Zero));
		using ServiceProvider services = new ServiceCollection().AddSingleton<TimeProvider>(clock).BuildServiceProvider();
		var context = new ValidationContext(new object(), services, null) { MemberName = "BirthDate" };

		ValidationResult? result = new MinimumAgeAttribute(18).GetValidationResult(DateOnly.Parse(birthDate, CultureInfo.InvariantCulture), context);

		Assert.Equal(valid, result == ValidationResult.Success);
	}
}
