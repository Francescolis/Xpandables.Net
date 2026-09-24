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

		// The provider now returns every validator of the type (the DataAnnotations one included) as a composite;
		// the instance under test is the ScopedValidator it built.
		_ = first.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator(typeof(ScopedEntity));
		ScopedValidator firstValidator = ScopedValidator.LastCreated!;
		_ = second.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator(typeof(ScopedEntity));
		ScopedValidator secondValidator = ScopedValidator.LastCreated!;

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
			_ = scope.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator(typeof(DisposableEntity));
			validator = DisposableValidator.LastCreated!;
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

	public sealed class ScopedValidator : Validator<ScopedEntity>
	{
		public ScopedValidator(RequestState state)
		{
			State = state;
			LastCreated = this;
		}

		public static ScopedValidator? LastCreated { get; private set; }

		public RequestState State { get; }

		public override IReadOnlyCollection<ValidationResult> Validate(ScopedEntity instance) => [];
	}

	public sealed class DisposableValidator : Validator<DisposableEntity>, IDisposable
	{
		public DisposableValidator() => LastCreated = this;

		public static DisposableValidator? LastCreated { get; private set; }

		public bool IsDisposed { get; private set; }

		public override IReadOnlyCollection<ValidationResult> Validate(DisposableEntity instance) => [];

		public void Dispose() => IsDisposed = true;
	}
}
