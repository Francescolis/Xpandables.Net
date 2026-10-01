using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Generated;

namespace System.Validations.Tests;

/// <summary>
/// The generated attribute validators give the results of Validator.TryValidateObject(validateAllProperties: true):
/// same messages, member names, order and short-circuits. The test may use reflection; the library may not.
/// </summary>
public sealed class GeneratedValidatorParityTests
{
	public static TheoryData<object> Instances() =>
	[
		new Customer(),                                                     // [Required] fails: the property's other rules are skipped
		new Customer { Name = "x", Email = "nope", Age = 200, Code = "a" }, // every other rule fails, in declaration order
		new Customer { Name = "Ada Lovelace", Email = "ada@example.org", Age = 36, Code = "AB12" },
		new Window { Width = 2, Height = 1 },                              // properties valid: the type attribute runs
		new Window { Width = 0, Height = 1 },                              // a property fails: the type attribute is skipped
		new Booking { From = new DateOnly(2026, 2, 1), To = new DateOnly(2026, 1, 1) }, // IValidatableObject
		new Booking { From = new DateOnly(2026, 1, 1), To = null },        // [Required] fails: IValidatableObject skipped
		new Derived(),                                                      // inherited and overridden properties
		new Positional(null!),                                              // attribute on the parameter: ignored by the BCL
		new Shapes { Color = (Color)42, Letter = 'z', Ratio = -2.5, Tags = ["a"], Level = "loud" },
		new Shapes { Color = Color.Red, Letter = 'b', Ratio = 0.5, Tags = ["a", "b"], Level = "low" },
		new Customer { Name = "", Email = "", Age = 1, Code = "" },        // empty strings
		new Account { Password = "secret", Confirm = "other" },             // [Compare] with [Display] on the other property
		new Account { Password = "", Confirm = "" },
		new Hidden(),                                                       // static and private-getter properties
	];

	[Theory]
	[MemberData(nameof(Instances))]
	public void GeneratedValidator_GivesTheResultsOfTryValidateObject(object instance)
	{
		List<ValidationResult> expected = [];
		_ = Validator.TryValidateObject(instance, new ValidationContext(instance), expected, validateAllProperties: true);

		IValidator generated = Generated(instance.GetType());
		IReadOnlyCollection<ValidationResult> actual = generated.Validate(instance);

		Assert.Equal(Render(expected), Render(actual));
	}

	[Fact]
	public void Parity_AttributeOnRecordParameter_IsIgnoredAsByTheBcl() =>
		GeneratedValidator_GivesTheResultsOfTryValidateObject(new Positional(null!));

	[Fact]
	public void Parity_InheritedAttributeOnOverride_IsApplied() =>
		Assert.Contains("Label", Render(Generated(typeof(Derived)).Validate(new Derived())), StringComparison.Ordinal);

	[Fact]
	public void Parity_AttributeArgumentsOfEveryShape() =>
		GeneratedValidator_GivesTheResultsOfTryValidateObject(new Shapes { Color = (Color)42, Letter = 'z', Ratio = -2.5, Tags = [], Level = "loud" });

	[Fact] // final review: the attribute errors come first, whatever the namespaces of the custom validators
	public void GeneratedValidator_RunsFirst() =>
		Assert.Equal(int.MinValue, Generated(typeof(Customer)).Order);

	[Fact]
	public void GeneratedValidator_NullInstance_ThrowsArgumentNullException() =>
		Assert.Throws<ArgumentNullException>(() => Generated(typeof(Customer)).Validate(null!));

	[Fact]
	public void GeneratedValidator_GivesAttributesTheCallerServices()
	{
		ServiceAware.Seen = null;
		IServiceProvider services = new SingleService(new Marker());

		_ = new GeneratedValidatorFactory(services).Create(typeof(Audited)).Validate(new Audited { Value = "x" });

		Assert.IsType<Marker>(ServiceAware.Seen);
	}

	private static IValidator Generated(Type type) => new GeneratedValidatorFactory(new SingleService(null)).Create(type);

	private static string Render(IEnumerable<ValidationResult> results) =>
		string.Join(" | ", results.Select(r => $"{r.ErrorMessage} [{string.Join(",", r.MemberNames)}]"));

	/// <summary>Builds the generated validator of a model of this file (reflection is fine in a test).</summary>
	private sealed class GeneratedValidatorFactory(IServiceProvider services)
	{
		public IValidator Create(Type model)
		{
			string name = model.FullName!.Replace("_", "__", StringComparison.Ordinal).Replace('.', '_').Replace('+', '_') + "AttributeValidator";
			Type validator = typeof(GeneratedValidatorParityTests).Assembly.GetType("System.ComponentModel.DataAnnotations.Generated." + name, throwOnError: true)!;
			return (IValidator)Activator.CreateInstance(validator, services)!;
		}
	}

	private sealed class SingleService(object? service) : IServiceProvider
	{
		public object? GetService(Type serviceType) => service;
	}

	public sealed class Marker;

	public enum Color { Red = 1, Green = 2 }

	public sealed class Customer : IRequiresValidation
	{
		[Required, StringLength(5, MinimumLength = 2), Display(Name = "Full name")]
		public string? Name { get; set; }

		[EmailAddress(ErrorMessage = "Bad e-mail")]
		public string? Email { get; set; }

		[Range(0, 120), DisplayName("Age in years")]
		public int Age { get; set; }

		[RegularExpression("^[A-Z]{2}[0-9]{2}$")]
		public string? Code { get; set; }
	}

	[WiderThanTall]
	public sealed class Window : IRequiresValidation
	{
		[Range(1, int.MaxValue)] public int Width { get; set; }
		[Range(1, int.MaxValue)] public int Height { get; set; }
	}

	public sealed class WiderThanTallAttribute : ValidationAttribute
	{
		public override bool IsValid(object? value) => value is not Window window || window.Width > window.Height;
	}

	public sealed class Booking : IRequiresValidation, IValidatableObject
	{
		[Required] public DateOnly? From { get; set; }
		[Required] public DateOnly? To { get; set; }

		public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
			To < From ? [new ValidationResult($"{validationContext.DisplayName}: To is before From.", [nameof(To)])] : [];
	}

	public class Base : IRequiresValidation
	{
		[Required] public virtual string? Label { get; set; }
		[Range(1, 5)] public int Rank { get; set; }
	}

	public sealed class Derived : Base
	{
		public override string? Label { get; set; }
		[Required] public string? Extra { get; set; }
	}

	// [Required] targets the parameter (ignored by the BCL); [property: Range] targets the property (applied).
	public sealed record Positional([Required] string Name, [property: Range(1, 5)] int Rank = 0) : IRequiresValidation;

	public sealed class Shapes : IRequiresValidation
	{
		[EnumDataType(typeof(Color))] public Color Color { get; set; }
		[AllowedValues('a', 'b')] public char Letter { get; set; }
		[Range(-1.0, 1.0)] public double Ratio { get; set; }
		[Length(2, 3)] public string[] Tags { get; set; } = [];
		[DeniedValues("loud", null)] public string? Level { get; set; }
	}

	public sealed class Account : IRequiresValidation
	{
		[Required, Display(Name = "Secret")] public string? Password { get; set; }
		[Compare(nameof(Password)), Display(Name = "Confirm password")] public string? Confirm { get; set; }
	}

	public sealed class Hidden : IRequiresValidation
	{
		[Required] public static string? Shared { get; set; }
		[Required] public string? WriteOnly { private get; set; }
		[Range(1, 5)] public int Rank { get; set; }

		public string? Peek() => WriteOnly;
	}

		public sealed class ServiceAware : ValidationAttribute
	{
		public static object? Seen { get; set; }

		protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
		{
			Seen = validationContext.GetService(typeof(Marker));
			return ValidationResult.Success;
		}
	}

	public sealed class Audited : IRequiresValidation
	{
		[ServiceAware] public string? Value { get; set; }
	}
}
