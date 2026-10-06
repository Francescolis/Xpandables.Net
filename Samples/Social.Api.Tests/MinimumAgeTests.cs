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
	public void Age_IsReadFromTheApiClock(string birthDate, bool valid) =>
		Assert.Equal(valid, IsValid(birthDate, new DateTimeOffset(2026, 10, 6, 23, 0, 0, TimeSpan.Zero)));

	[Theory] // the 18th birthday of a 29 February falls on the 28 February of a non-leap year
	[InlineData("2026-02-27", false)]
	[InlineData("2026-02-28", true)]
	public void LeapDayBirth_IsEighteenOnThe28thOfFebruary(string today, bool valid) =>
		Assert.Equal(valid, IsValid("2008-02-29", DateTimeOffset.Parse(today + "T12:00:00Z", CultureInfo.InvariantCulture)));

	private static bool IsValid(string birthDate, DateTimeOffset now)
	{
		var clock = new FakeTimeProvider(now);
		using ServiceProvider services = new ServiceCollection().AddSingleton<TimeProvider>(clock).BuildServiceProvider();
		var context = new ValidationContext(new object(), services, null) { MemberName = "BirthDate" };

		return new MinimumAgeAttribute(18).GetValidationResult(DateOnly.Parse(birthDate, CultureInfo.InvariantCulture), context) == ValidationResult.Success;
	}
}
