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
		services.AddScoped<IDataUnitOfWork>(_ => new AspNetCoreCorrectnessTests.TrackingUnitOfWork(new AspNetCoreCorrectnessTests.TrackingTransaction()))
			.AddXValidator<ValidatedCommand, ValidatedCommandValidator>()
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

	[Fact] // owner ruling: a request that requires a unit of work never runs without one
	public void ClosedRegistrations_WithoutAUnitOfWork_FailToResolve()
	{
		var services = new ServiceCollection();
		services.AddXDataUnitOfWorkBehavior<ValidatedCommand, int>()
			.AddXDataUnitOfWorkBehavior<VoidCommand>();
		using ServiceProvider provider = services.BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();

		_ = Assert.Throws<InvalidOperationException>(() => scope.ServiceProvider.GetServices<IPipelineBehavior<ValidatedCommand, int>>().ToArray());
		_ = Assert.Throws<InvalidOperationException>(() => scope.ServiceProvider.GetServices<IPipelineBehavior<VoidCommand>>().ToArray());
	}

	public sealed record VoidCommand : IRequest, IRequiresDataUnitOfWork;

	public sealed record ValidatedCommand : IRequest<int>, IRequiresValidation, IRequiresDataUnitOfWork;

	internal sealed class ValidatedCommandValidator : Validator<ValidatedCommand>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(ValidatedCommand instance) => [];
	}
}
