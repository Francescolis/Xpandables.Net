using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Handlers;

using Microsoft.Extensions.DependencyInjection;

namespace AspNetCore.Net.Tests;

/// <summary>A1: the closed registrations the generated AddX{Assembly}Handlers calls for the AspNetCore.Net behaviors.</summary>
public sealed class BehaviorRegistrationTests
{
	[Fact] // Review Focus 2: a value-type response, both markers
	public void ClosedRegistrations_ResolveBothBehaviors_ForAValueTypeResponse()
	{
		var services = new ServiceCollection();
		services.AddXValidator<ValidatedCommand, ValidatedCommandValidator>()
			.AddXValidationBehavior<ValidatedCommand, int>()
			.AddXDataUnitOfWorkBehavior<ValidatedCommand, int>()
			.AddXDataUnitOfWorkBehavior<ValidatedCommand, int>();
		using ServiceProvider provider = services.BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();

		IPipelineBehavior<ValidatedCommand, int>[] behaviors = [.. scope.ServiceProvider.GetServices<IPipelineBehavior<ValidatedCommand, int>>()];

		Assert.Equal(2, behaviors.Length);
		Assert.Contains(behaviors, behavior => behavior is ValidationBehavior<ValidatedCommand, int>);
		Assert.Contains(behaviors, behavior => behavior is DataUnitOfWorkBehavior<ValidatedCommand, int>);
	}

	public sealed record ValidatedCommand : IRequest<int>, IRequiresValidation, IRequiresDataUnitOfWork;

	internal sealed class ValidatedCommandValidator : Validator<ValidatedCommand>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(ValidatedCommand instance) => [];
	}
}
