using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.DependencyInjection;

namespace System.Validations.Tests;

public sealed class GeneratedRegistrationTests
{
	[Fact]
	public void GeneratedRegistration_AttributesAndCustomValidatorBothRun()
	{
		using ServiceProvider provider = new ServiceCollection().AddXSystemValidationsTestsValidators().BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();

		IReadOnlyCollection<ValidationResult> results = scope.ServiceProvider.GetRequiredService<IValidatorProvider>()
			.GetRequiredValidator(typeof(Ticket)).Validate(new Ticket { Seat = null, Row = 0 });

		Assert.Contains(results, r => r.MemberNames.Contains(nameof(Ticket.Seat)));   // [Required], generated
		Assert.Contains(results, r => r.MemberNames.Contains(nameof(Ticket.Row)));    // TicketRule, custom
	}

	[Fact] // Review Focus 4
	public void Registration_ByLibraryAndByHand_RunsEachValidatorOnce()
	{
		using ServiceProvider provider = new ServiceCollection()
			.AddXSystemValidationsTestsValidators()
			.AddXSystemValidationsTestsValidators()
			.AddXValidator<Ticket, TicketRule>()
			.BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();

		IReadOnlyCollection<ValidationResult> results = scope.ServiceProvider.GetRequiredService<ICompositeValidator<Ticket>>()
			.Validate(new Ticket { Seat = null, Row = 0 });

		Assert.Equal(2, results.Count);
	}

	public sealed class Ticket : IRequiresValidation
	{
		[Required] public string? Seat { get; set; }
		public int Row { get; set; }
	}

	public sealed class TicketRule : Validator<Ticket>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(Ticket instance) =>
			instance.Row > 0 ? [] : [new ValidationResult("Row must be positive.", [nameof(Ticket.Row)])];
	}
}
