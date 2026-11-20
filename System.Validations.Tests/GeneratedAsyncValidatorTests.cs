using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.DependencyInjection;

namespace System.Validations.Tests;

/// <summary>
/// .NET 11 asynchronous validation: for a type with an <see cref="AsyncValidationAttribute"/> or implementing
/// <see cref="IAsyncValidatableObject"/>, the generated validator's ValidateAsync gives the results of
/// Validator.TryValidateObjectAsync(validateAllProperties: true): same messages, member names and short-circuits. A type
/// without an asynchronous rule keeps the synchronous validation as its asynchronous form. The test may use reflection;
/// the library may not.
/// </summary>
public sealed class GeneratedAsyncValidatorTests
{
	public static TheoryData<object> Instances() =>
	[
		new Signup(),                                          // [Required] fails: the asynchronous attribute is skipped
		new Signup { Name = "taken", Age = 30 },               // the asynchronous attribute fails
		new Signup { Name = "averyveryverylongname", Age = 0 }, // synchronous failures, then the asynchronous one
		new Signup { Name = "ada", Age = 36 },                 // valid
		new Reservation { Email = "a@b.c", Day = new DateOnly(2025, 12, 31) }, // IAsyncValidatableObject fails
		new Reservation { Email = null, Day = new DateOnly(2025, 12, 31) },    // a property fails: the object is not validated
		new Reservation { Email = "a@b.c", Day = new DateOnly(2026, 1, 1) },
		new Batch { Size = 5 },                                // the asynchronous type attribute fails
		new Batch { Size = 0 },                                // a property fails: the type attribute is skipped
		new Batch { Size = 2 },
	];

	[Theory]
	[MemberData(nameof(Instances))]
	public async Task GeneratedValidateAsync_GivesTheResultsOfTryValidateObjectAsync(object instance)
	{
		List<ValidationResult> expected = [];
		_ = await Validator.TryValidateObjectAsync(instance, new ValidationContext(instance), expected, validateAllProperties: true);

		IReadOnlyCollection<ValidationResult> actual = await Generated(instance.GetType()).ValidateAsync(instance);

		Assert.Equal(Render(expected), Render(actual));
	}

	[Fact]
	public async Task RegisteredValidator_RunsTheAsynchronousRules()
	{
		// The path of the mediator's ValidationBehavior and of the endpoint validation: the provider's validator, awaited.
		await using ServiceProvider provider = new ServiceCollection().AddXSystemValidationsTestsValidators().BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IValidatorProvider validators = scope.ServiceProvider.GetRequiredService<IValidatorProvider>();

		IReadOnlyCollection<ValidationResult> taken = await validators.GetRequiredValidator(typeof(Signup)).ValidateAsync(new Signup { Name = "taken", Age = 30 });
		IReadOnlyCollection<ValidationResult> early = await validators.GetRequiredValidator(typeof(Reservation)).ValidateAsync(new Reservation { Email = "a@b.c", Day = new DateOnly(2025, 1, 1) });

		Assert.Equal("Name is taken. [Name]", Render(taken));
		Assert.Equal("No reservation before 2026. [Day]", Render(early));
	}

	[Fact]
	public async Task GeneratedValidateAsync_PassesTheTokenToTheAsynchronousRules()
	{
		using CancellationTokenSource cancelled = new();
		await cancelled.CancelAsync();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
			await Generated(typeof(Signup)).ValidateAsync(new Signup { Name = "ada", Age = 36 }, cancelled.Token));
	}

	[Fact]
	public void GeneratedValidate_KeepsTheSynchronousPath_WhereTheAsynchronousRuleThrows() =>
		// .NET's convention for an asynchronous-only attribute: its synchronous form throws, so the caller learns to await.
		Assert.Throws<InvalidOperationException>(() => Generated(typeof(Signup)).Validate(new Signup { Name = "ada", Age = 36 }));

	[Fact]
	public void TypeWithoutAsynchronousRule_HasNoGeneratedValidateAsync()
	{
		Type validator = GeneratedType(typeof(GeneratedValidatorParityTests.Customer));
		Assert.Null(validator.GetMethod(nameof(IValidator.ValidateAsync), Reflection.BindingFlags.Public | Reflection.BindingFlags.Instance | Reflection.BindingFlags.DeclaredOnly));
	}

	private static IValidator Generated(Type model) => (IValidator)Activator.CreateInstance(GeneratedType(model), new NoServices())!;

	private static Type GeneratedType(Type model)
	{
		string name = model.FullName!.Replace("_", "__", StringComparison.Ordinal).Replace('.', '_').Replace('+', '_') + "AttributeValidator";
		return typeof(GeneratedAsyncValidatorTests).Assembly.GetType("System.ComponentModel.DataAnnotations.Generated." + name, throwOnError: true)!;
	}

	private static string Render(IEnumerable<ValidationResult> results) =>
		string.Join(" | ", results.Select(r => $"{r.ErrorMessage} [{string.Join(",", r.MemberNames)}]"));

	private sealed class NoServices : IServiceProvider
	{
		public object? GetService(Type serviceType) => null;
	}

	/// <summary>An asynchronous rule, as .NET documents one: the synchronous form throws.</summary>
	[AttributeUsage(AttributeTargets.Property)]
	public sealed class UniqueNameAttribute : AsyncValidationAttribute
	{
		protected override ValidationResult? IsValid(object? value, ValidationContext validationContext) =>
			throw new InvalidOperationException("Validate this attribute with IsValidAsync.");

		protected override async Task<ValidationResult?> IsValidAsync(object? value, ValidationContext validationContext, CancellationToken cancellationToken)
		{
			await Task.Yield();
			cancellationToken.ThrowIfCancellationRequested();
			return value is "taken"
				? new ValidationResult($"{validationContext.DisplayName} is taken.", [validationContext.MemberName!])
				: ValidationResult.Success;
		}
	}

	[AttributeUsage(AttributeTargets.Class)]
	public sealed class EvenSizeAttribute : AsyncValidationAttribute
	{
		protected override ValidationResult? IsValid(object? value, ValidationContext validationContext) =>
			throw new InvalidOperationException("Validate this attribute with IsValidAsync.");

		protected override async Task<ValidationResult?> IsValidAsync(object? value, ValidationContext validationContext, CancellationToken cancellationToken)
		{
			await Task.Yield();
			return value is Batch { Size: var size } && size % 2 != 0
				? new ValidationResult("The size must be even.")
				: ValidationResult.Success;
		}
	}

	public sealed class Signup : IRequiresValidation
	{
		[Required, StringLength(10), UniqueName]
		public string? Name { get; set; }

		[Range(1, 120)]
		public int Age { get; set; }
	}

	public sealed class Reservation : IRequiresValidation, IAsyncValidatableObject
	{
		[Required]
		public string? Email { get; set; }

		public DateOnly Day { get; set; }

		public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
			throw new InvalidOperationException("Validate this type with ValidateAsync.");

		public async IAsyncEnumerable<ValidationResult> ValidateAsync(
			ValidationContext validationContext,
			[Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
		{
			await Task.Yield();
			if (Day < new DateOnly(2026, 1, 1))
			{
				yield return new ValidationResult("No reservation before 2026.", [nameof(Day)]);
			}
		}
	}

	[EvenSize]
	public sealed class Batch : IRequiresValidation
	{
		[Range(1, 10)]
		public int Size { get; set; }
	}
}
