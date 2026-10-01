using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.DependencyInjection;

namespace System.Validations.Tests;

/// <summary>Validators are built and released in the caller's scope; registering twice duplicates nothing
/// (archive 67fc207f).</summary>
public sealed class ValidatorScopeTests
{
	[Fact]
	public void Validator_IsBuiltInTheCallerScope()
	{
		using ServiceProvider root = Build();
		using IServiceScope first = root.CreateScope();
		using IServiceScope second = root.CreateScope();

		var a = (ScopedValidator)first.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator(typeof(Entity))!;
		var b = (ScopedValidator)second.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator(typeof(Entity))!;

		Assert.NotSame(a.Dependency, b.Dependency);
	}

	[Fact]
	public void DisposableValidator_IsReleasedWithTheCallerScope()
	{
		using ServiceProvider root = Build();
		ScopedValidator validator;
		using (IServiceScope scope = root.CreateScope())
		{
			validator = (ScopedValidator)scope.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator(typeof(Entity))!;
		}

		Assert.True(validator.IsDisposed);
	}

	[Fact]
	public void RegisteringTwice_DuplicatesNothing()
	{
		ServiceCollection services = new();
		services.AddScoped<Dependency>();

		services.AddXValidator<Entity, ScopedValidator>().AddXValidator<Entity, ScopedValidator>();

		Assert.Single(services, d => d.ServiceType == typeof(IValidator<Entity>));
		Assert.Single(services, d => d.ServiceType == typeof(IValidatorResolver));
		Assert.Single(services, d => d.ServiceType == typeof(ICompositeValidator<Entity>));
		Assert.Single(services, d => d.ServiceType == typeof(IValidatorProvider));
	}

	private static ServiceProvider Build()
	{
		ServiceCollection services = new();
		services.AddScoped<Dependency>();
		services.AddXValidator<Entity, ScopedValidator>();
		return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
	}

	public sealed record Entity : IRequiresValidation;

	public sealed class Dependency;

	internal sealed class ScopedValidator(Dependency dependency) : Validator<Entity>, IDisposable
	{
		public Dependency Dependency => dependency;
		public bool IsDisposed { get; private set; }
		public override IReadOnlyCollection<ValidationResult> Validate(Entity instance) => [];
		public void Dispose() => IsDisposed = true;
	}
}
