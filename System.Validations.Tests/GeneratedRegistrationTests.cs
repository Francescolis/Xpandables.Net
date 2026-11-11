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

		IValidator validator = scope.ServiceProvider.GetRequiredService<IValidatorProvider>().GetRequiredValidator(typeof(Ticket));

		Assert.Contains(validator.Validate(new Ticket { Seat = null, Row = 1 }), r => r.MemberNames.Contains(nameof(Ticket.Seat)));   // [Required], generated
		Assert.Contains(validator.Validate(new Ticket { Seat = "A1", Row = 0 }), r => r.MemberNames.Contains(nameof(Ticket.Row)));    // TicketRule, custom, once the attributes pass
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

		ICompositeValidator<Ticket> composite = scope.ServiceProvider.GetRequiredService<ICompositeValidator<Ticket>>();

		Assert.Single(composite.Validate(new Ticket { Seat = null, Row = 1 }));   // the attribute validator, once
		Assert.Single(composite.Validate(new Ticket { Seat = "A1", Row = 0 }));   // TicketRule, once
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
