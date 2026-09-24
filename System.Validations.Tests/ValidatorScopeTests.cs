namespace System.Validations.Tests;

using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Pins that validators are built in the scope of the caller.
/// <para>
/// The validator factory was registered as a singleton, so the provider it resolved validators from
/// was the root. A validator depending on a scoped service was then built outside the request —
/// rejected under scope validation, or silently shared by every concurrent request — and each
/// disposable transient validator was kept by the root container until shutdown.
/// </para>
/// </summary>
public sealed class ValidatorScopeTests
{
	[Fact]
	public void Validator_Should_Be_Built_In_The_Caller_Scope()
	{
		using ServiceProvider provider = BuildProvider();
		using IServiceScope first = provider.CreateScope();
		using IServiceScope second = provider.CreateScope();

		var firstValidator = (ScopedValidator)first.ServiceProvider.GetRequiredService<IValidatorProvider>()
			.TryGetValidator(typeof(ScopedEntity))!;
		var secondValidator = (ScopedValidator)second.ServiceProvider.GetRequiredService<IValidatorProvider>()
			.TryGetValidator(typeof(ScopedEntity))!;

		Assert.Same(first.ServiceProvider.GetRequiredService<RequestState>(), firstValidator.State);
		Assert.Same(second.ServiceProvider.GetRequiredService<RequestState>(), secondValidator.State);
		Assert.NotSame(firstValidator.State, secondValidator.State);
	}

	[Fact]
	public void Disposable_Validator_Should_Be_Released_With_The_Caller_Scope()
	{
		using ServiceProvider provider = BuildProvider();

		DisposableValidator validator;
		using (IServiceScope scope = provider.CreateScope())
		{
			validator = (DisposableValidator)scope.ServiceProvider.GetRequiredService<IValidatorProvider>()
				.TryGetValidator(typeof(DisposableEntity))!;
			Assert.False(validator.IsDisposed);
		}

		Assert.True(validator.IsDisposed);
	}

	[Fact]
	public void Registering_Validators_Twice_Should_Not_Duplicate_Them()
	{
		var services = new ServiceCollection();
		services.AddScoped<RequestState>();
		services.AddXValidators(typeof(ValidatorScopeTests).Assembly);
		services.AddXValidators(typeof(ValidatorScopeTests).Assembly);

		Assert.Single(services, d => d.ServiceType == typeof(IValidator<>) && d.ImplementationType == typeof(DefaultValidator<>));
		Assert.Single(services, d => d.ServiceType == typeof(IValidator<ScopedEntity>));
		Assert.Single(services, d => d.ServiceType == typeof(IValidatorResolver)
			&& d.ImplementationType == typeof(ValidatorResolver<ScopedEntity>));
	}

	private static ServiceProvider BuildProvider()
	{
		var services = new ServiceCollection();
		services.AddScoped<RequestState>();
		services.AddXValidators(typeof(ValidatorScopeTests).Assembly);
		return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
	}

	public sealed class RequestState;

	public sealed record ScopedEntity : IRequiresValidation;

	public sealed record DisposableEntity : IRequiresValidation;

	public sealed class ScopedValidator(RequestState state) : Validator<ScopedEntity>
	{
		public RequestState State { get; } = state;

		public override IReadOnlyCollection<ValidationResult> Validate(ScopedEntity instance) => [];
	}

	public sealed class DisposableValidator : Validator<DisposableEntity>, IDisposable
	{
		public bool IsDisposed { get; private set; }

		public override IReadOnlyCollection<ValidationResult> Validate(DisposableEntity instance) => [];

		public void Dispose() => IsDisposed = true;
	}
}
