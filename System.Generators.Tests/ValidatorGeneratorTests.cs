using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Linq;
using System.Reflection;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace System.Generators.Tests;

/// <summary>The generated attribute validators: what is generated, that it compiles, and what is reported.</summary>
public sealed class ValidatorGeneratorTests
{
	private const string Usings = """
		using System;
		using System.Collections.Generic;
		using System.ComponentModel;
		using System.ComponentModel.DataAnnotations;

		""";

	[Fact]
	public void TypeWithAttributes_GetsAValidatorThatCompiles()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}
			""", "App");

		AssertClean(run);
		Assert.Contains(
			"internal sealed partial class App_OrderAttributeValidator(global::System.IServiceProvider services) : global::System.ComponentModel.DataAnnotations.AttributeValidator<global::App.Order>",
			run.Output,
			StringComparison.Ordinal);
	}

	[Fact]
	public void Output_Compiles_ForEveryArgumentShape()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public enum Color { Red = 1, Green = 2 }
			public enum Mode { Off, On }

			public sealed class ModeAttribute : ValidationAttribute
			{
				public Mode Expected { get; set; }
				public override bool IsValid(object? value) => true;
			}

			[Mode(Expected = Mode.On, ErrorMessage = "type")]
			public sealed class Shapes : IRequiresValidation
			{
				[EnumDataType(typeof(Color))] public Color Color { get; set; }
				[AllowedValues('a', 'b')] public char Letter { get; set; }
				[Range(-1.0, 1.0)] public double Ratio { get; set; }
				[Range(-5, 5)] public int Small { get; set; }
				[Range(typeof(decimal), "0.1", "9.9")] public decimal Price { get; set; }
				[Length(2, 3)] public string[] Tags { get; set; } = [];
				[DeniedValues("loud", null)] public string? Level { get; set; }
				[StringLength(5, MinimumLength = 2), Display(Name = "Full name")] public string? Name { get; set; }
				[DisplayName("Code"), RegularExpression("^[A-Z]{2}\\d{2}$")] public string? Code { get; set; }
				[Mode(Expected = Mode.Off)] public int Flag { get; set; }
			}
			""", "App");

		AssertClean(run);
		Assert.Contains("App_ShapesAttributeValidator", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void TypeWithoutRules_GetsNothing()
	{
		GeneratorRun run = RunApplication(Usings + """
			namespace App;

			public sealed class Plain : IRequiresValidation
			{
				public string? Name { get; set; }
			}
			""", "App");

		Diagnostic diagnostic = Assert.Single(run.Result.Diagnostics);
		Assert.Equal("XVA004", diagnostic.Id);
		Assert.All(run.Errors, e => Assert.Equal("XVA004", e.Id));
		Assert.DoesNotContain("AttributeValidator", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void ValidatedTypeWithoutRulesOrValidator_ReportsXVA004()
	{
		GeneratorRun run = RunApplication(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation;
			""", "App");

		Diagnostic diagnostic = Assert.Single(run.Result.Diagnostics, d => d.Id == "XVA004");
		Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
		Assert.Contains("Order", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.Contains(diagnostic.Location.SourceTree, run.Compilation.SyntaxTrees);
	}

	[Fact]
	public void ValidatedTypeWithAValidator_DoesNotReportXVA004()
	{
		GeneratorRun run = RunApplication(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation;

			public sealed class OrderRules : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		Assert.DoesNotContain(run.Result.Diagnostics, d => d.Id == "XVA004");
	}

	[Fact]
	public void ReplacingValidator_TheAttributeValidatorIsNotRegistered()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Range(1, 9)] public int Rank { get; set; }
			}

			[ReplacesAttributeValidation]
			public sealed class OrderRules : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		Assert.Contains("AddXReplacingValidator<global::App.Order, global::App.OrderRules>", run.Output, StringComparison.Ordinal);
		Assert.DoesNotContain("AddXValidator<global::App.Order, global::System.ComponentModel.DataAnnotations.Generated.", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void ExcludedValidator_ValidatesTheType_NoXVA004AndNoRegistration()
	{
		GeneratorRun run = RunApplication(Usings + """
			namespace App;

			public sealed class ExcludeFromRegistrationAttribute : System.Attribute;

			public sealed class Order : IRequiresValidation;

			[ExcludeFromRegistration]
			public sealed class OrderRules : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		Assert.DoesNotContain(run.Result.Diagnostics, d => d.Id == "XVA004");
		Assert.DoesNotContain("global::App.OrderRules", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void ReplacingValidator_UnbuildableAttribute_NoXVA003AndCompiles()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				private sealed class OddAttribute : ValidationAttribute
				{
					public override bool IsValid(object? value) => true;
				}

				[Odd] public string? Name { get; set; }
			}

			[ReplacesAttributeValidation]
			public sealed class OrderRules : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		Assert.DoesNotContain(run.Result.Diagnostics, d => d.Id == "XVA003");
		Assert.Empty(run.Errors);
		Assert.Contains("AddXReplacingValidator<global::App.Order, global::App.OrderRules>", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void ReplacesAttribute_IsInherited_ByDerivedValidators()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Range(1, 9)] public int Rank { get; set; }
			}

			[ReplacesAttributeValidation]
			public abstract class BaseRules : Validator<Order>;

			public sealed class OrderRules : BaseRules
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		Assert.Contains("AddXReplacingValidator<global::App.Order, global::App.OrderRules>", run.Output, StringComparison.Ordinal);
		Assert.DoesNotContain("AddXValidator<global::App.Order, global::System.ComponentModel.DataAnnotations.Generated.", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void ReplacingValidatorOfTwoTypes_ReplacesBoth()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Range(1, 9)] public int Rank { get; set; }
			}

			public sealed class Line : IRequiresValidation
			{
				[Range(1, 9)] public int Rank { get; set; }
			}

			[ReplacesAttributeValidation]
			public sealed class Rules : Validator<Order>, IValidator<Line>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
				public IReadOnlyCollection<ValidationResult> Validate(Line instance) => [];
				public ValueTask<IReadOnlyCollection<ValidationResult>> ValidateAsync(Line instance, System.Threading.CancellationToken cancellationToken = default) => new(Validate(instance));
			}
			""", "App");

		Assert.Contains("AddXReplacingValidator<global::App.Order, global::App.Rules>", run.Output, StringComparison.Ordinal);
		Assert.Contains("AddXReplacingValidator<global::App.Line, global::App.Rules>", run.Output, StringComparison.Ordinal);
		Assert.DoesNotContain(run.Output.Split('\n').Where(line => line.Contains("Validator<", StringComparison.Ordinal) && line.Contains(".AddX", StringComparison.Ordinal)), line => line.Contains("Generated.", StringComparison.Ordinal));
	}

	[Fact]
	public void RuleOnlyOnAnInternalProperty_ReportsXVA004()
	{
		GeneratorRun run = RunApplication(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Required] internal string? Name { get; set; }
			}
			""", "App");

		Assert.Single(run.Result.Diagnostics, d => d.Id == "XVA004");
	}

	[Fact]
	public void PrivateValidatorOfARuleLessType_ReportsXVA001AndXVA004()
	{
		GeneratorRun run = RunApplication(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation;

			public static class Holder
			{
				private sealed class Hidden : Validator<Order>
				{
					public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
				}
			}
			""", "App");

		// The private validator is not registered (XVA001), so nothing registered validates the type: both are reported.
		Assert.Single(run.Result.Diagnostics, d => d.Id == "XVA001");
		Assert.Single(run.Result.Diagnostics, d => d.Id == "XVA004");
	}

	[Fact]
	public void ExcludedReplacingValidator_StillReplacesTheAttributeValidator()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class ExcludeFromRegistrationAttribute : System.Attribute;

			public sealed class Order : IRequiresValidation
			{
				[Range(1, 9)] public int Rank { get; set; }
			}

			[ExcludeFromRegistration, ReplacesAttributeValidation]
			public sealed class OrderRules : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		Assert.DoesNotContain("AddXValidator<global::App.Order,", run.Output, StringComparison.Ordinal);
		Assert.DoesNotContain("global::App.OrderRules", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void IValidatableObjectOnly_GetsAValidator()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Self : IRequiresValidation, IValidatableObject
			{
				public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) => [];
			}
			""", "App");

		Assert.Empty(run.Errors);
		Assert.Contains("App_SelfAttributeValidator", run.Output, StringComparison.Ordinal);
		Assert.Contains("GeneratedValidation.ValidateObject", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void GenericOrAbstractType_GetsNoAttributeValidator()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public abstract class Base : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}

			public sealed class Box<T> : IRequiresValidation
			{
				[Required] public T? Value { get; set; }
			}
			""", "App");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain("App_BaseAttributeValidator", run.Output, StringComparison.Ordinal);
		Assert.DoesNotContain("Box", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void AttributeWithInaccessibleConstructor_ReportsXVA003()
	{
		CSharpCompilation library = Compile(Usings + """
			namespace Lib;

			public sealed class OddAttribute : ValidationAttribute
			{
				internal OddAttribute() { }
				public override bool IsValid(object? value) => true;
			}
			""", "Lib");

		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Lib.Odd] public string? Name { get; set; }
			}
			""", "App", library.ToMetadataReference());

		Diagnostic diagnostic = Assert.Single(run.Result.Diagnostics, d => d.Id == "XVA003");
		Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
		Assert.Contains("OddAttribute", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.DoesNotContain("App_OrderAttributeValidator", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void ContractsAssembly_GetsNothing()
	{
		GeneratorRun run = Run("""
			namespace System.ComponentModel.DataAnnotations
			{
				public interface IRequiresValidation;

				public sealed class Order : IRequiresValidation
				{
					[Required] public string? Name { get; set; }
				}
			}
			""", "Contracts");

		Assert.Empty(run.Result.GeneratedTrees);
	}

	[Fact]
	public void Registration_RegistersEveryValidatorAndAttributeValidator()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}

			public sealed class Line : IRequiresValidation
			{
				[Range(1, 9)] public int Quantity { get; set; }
			}

			public sealed class OrderRule : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		Assert.Empty(run.Errors);
		Assert.Contains("public static class AppValidatorRegistrations", run.Output, StringComparison.Ordinal);
		Assert.Contains("public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddXAppValidators(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)", run.Output, StringComparison.Ordinal);
		Assert.Contains("AddXValidator<global::App.Order, global::App.OrderRule>(services);", run.Output, StringComparison.Ordinal);
		Assert.Contains("AddXValidator<global::App.Order, global::System.ComponentModel.DataAnnotations.Generated.App_OrderAttributeValidator>(services);", run.Output, StringComparison.Ordinal);
		Assert.Contains("AddXValidator<global::App.Line, global::System.ComponentModel.DataAnnotations.Generated.App_LineAttributeValidator>(services);", run.Output, StringComparison.Ordinal);
	}

	[Fact] // defect: the mark must be compiled into the attribute validator, no reflection at run time
	public void MarkedValidator_IsRecognizedByTheAttributeValidator()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}

			[RunsAfterFailedAttributes]
			public sealed class OrderAudit : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}

			public sealed class OrderRule : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		AssertClean(run);
		Assert.Contains(
			"protected override bool RunsAfterFailure(global::System.ComponentModel.DataAnnotations.IValidator<global::App.Order> validator) =>",
			run.Output,
			StringComparison.Ordinal);
		Assert.Contains("validator is global::App.OrderAudit;", run.Output, StringComparison.Ordinal);
		Assert.DoesNotContain("global::App.OrderRule;", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void WithoutMarkedValidator_NoOverrideIsGenerated()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}
			""", "App");

		AssertClean(run);
		Assert.DoesNotContain("RunsAfterFailure", run.Output, StringComparison.Ordinal);
	}

	[Fact] // defect: a marked base and its derived validator gave a subsumed pattern in the generated test
	public void MarkedBaseAndDerivedValidator_GenerateCleanCode()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}

			[RunsAfterFailedAttributes]
			public class AuditBase : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}

			public sealed class AuditDerived : AuditBase;
			""", "App");

		AssertClean(run);
		Assert.Contains("validator is global::App.AuditBase || validator is global::App.AuditDerived;", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void TwoMarkedValidators_AreBothRecognized_Sorted()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}

			[RunsAfterFailedAttributes]
			public sealed class ZAudit : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}

			[RunsAfterFailedAttributes]
			public sealed class AAudit : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		AssertClean(run);
		Assert.Contains("validator is global::App.AAudit || validator is global::App.ZAudit;", run.Output, StringComparison.Ordinal);
	}

	[Fact] // a [JsonPropertyName] member is named by its JSON path
	public void JsonNamedProperty_IsRenamedToItsJsonPath()
	{
		GeneratorRun run = Run(Usings + """
			using System.Text.Json.Serialization;

			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Required, JsonPropertyName("order_reference")] public string? Reference { get; set; }
				[Required] public string? Customer { get; set; }
			}
			""", "App");

		AssertClean(run);
		Assert.Contains("\"Reference\" => \"$.order_reference\",", run.Output, StringComparison.Ordinal);
		Assert.Contains("global::System.ComponentModel.DataAnnotations.GeneratedValidation.Rename(errors, MemberName)", run.Output, StringComparison.Ordinal);
		Assert.DoesNotContain("\"Customer\" =>", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void JsonNamedProperty_OfAValidatableObjectWithoutAttributes_IsRenamed()
	{
		GeneratorRun run = Run(Usings + """
			using System.Text.Json.Serialization;

			namespace App;

			public sealed class Order : IRequiresValidation, IValidatableObject
			{
				[JsonPropertyName("order_reference")] public string? Reference { get; set; }
				public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) => [];
			}
			""", "App");

		AssertClean(run);
		Assert.Contains("\"Reference\" => \"$.order_reference\",", run.Output, StringComparison.Ordinal);
		Assert.Contains("GeneratedValidation.Rename(errors, MemberName)", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void InheritedJsonNamedProperty_IsRenamed()
	{
		GeneratorRun run = Run(Usings + """
			using System.Text.Json.Serialization;

			namespace App;

			public abstract class Base
			{
				[Required, JsonPropertyName("base_ref")] public string? Reference { get; set; }
			}

			public sealed class Order : Base, IRequiresValidation
			{
				[Required] public string? Customer { get; set; }
			}
			""", "App");

		AssertClean(run);
		Assert.Contains("\"Reference\" => \"$.base_ref\",", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void JsonNameNeedingEscaping_IsEmittedAsAValidLiteral()
	{
		GeneratorRun run = Run(Usings + """
			using System.Text.Json.Serialization;

			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Required, JsonPropertyName("a\"b\\c")] public string? Reference { get; set; }
			}
			""", "App");

		AssertClean(run);
		Assert.Contains("\"Reference\" => \"$.a\\\"b\\\\c\",", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void WithoutJsonPropertyName_NoRenameIsEmitted()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Required] public string? Customer { get; set; }
			}
			""", "App");

		AssertClean(run);
		Assert.DoesNotContain("Rename(", run.Output, StringComparison.Ordinal);
		Assert.DoesNotContain("MemberName", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void OneMarkedValidatorOfTwoTypes_IsRecognizedByEachAttributeValidator()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}

			public sealed class Line : IRequiresValidation
			{
				[Required] public string? Sku { get; set; }
			}

			[RunsAfterFailedAttributes]
			public sealed class Audit : IValidator<Order>, IValidator<Line>
			{
				public int Order => 0;
				public IReadOnlyCollection<ValidationResult> Validate(object instance) => [];
				public IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
				public IReadOnlyCollection<ValidationResult> Validate(Line instance) => [];
				public System.Threading.Tasks.ValueTask<IReadOnlyCollection<ValidationResult>> ValidateAsync(object instance, System.Threading.CancellationToken cancellationToken = default) => new(Validate(instance));
				public System.Threading.Tasks.ValueTask<IReadOnlyCollection<ValidationResult>> ValidateAsync(Order instance, System.Threading.CancellationToken cancellationToken = default) => new(Validate(instance));
				public System.Threading.Tasks.ValueTask<IReadOnlyCollection<ValidationResult>> ValidateAsync(Line instance, System.Threading.CancellationToken cancellationToken = default) => new(Validate(instance));
			}
			""", "App");

		AssertClean(run);
		Assert.Contains("protected override bool RunsAfterFailure(global::System.ComponentModel.DataAnnotations.IValidator<global::App.Order> validator) =>", run.Output, StringComparison.Ordinal);
		Assert.Contains("protected override bool RunsAfterFailure(global::System.ComponentModel.DataAnnotations.IValidator<global::App.Line> validator) =>", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void InheritedMark_IsRecognizedOnTheDerivedValidator()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}

			[RunsAfterFailedAttributes]
			public abstract class AuditBase : Validator<Order>;

			public sealed class OrderAudit : AuditBase
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		AssertClean(run);
		Assert.Contains("validator is global::App.OrderAudit;", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void MarkedValidatorExcludedFromRegistration_GetsNoOverride()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class ExcludeFromRegistrationAttribute : System.Attribute;

			public sealed class Order : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}

			[RunsAfterFailedAttributes, ExcludeFromRegistration]
			public sealed class OrderAudit : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		AssertClean(run);
		Assert.DoesNotContain("RunsAfterFailure", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void PrivateNestedValidator_ReportsXVA001()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation;

			public static class Holder
			{
				private sealed class Hidden : Validator<Order>
				{
					public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
				}
			}
			""", "App");

		Diagnostic diagnostic = Assert.Single(run.Result.Diagnostics, d => d.Id == "XVA001");
		Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
		Assert.Contains("Hidden", diagnostic.GetMessage(), StringComparison.Ordinal);
		// A #pragma warning disable suppresses a generator warning only when its location is in a syntax tree of the compilation.
		Assert.Contains(diagnostic.Location.SourceTree, run.Compilation.SyntaxTrees);
		Assert.DoesNotContain("Hidden>", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void FileLocalValidatedType_ReportsXVA001()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			file sealed class Secret : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}
			""", "App");

		Assert.Contains(run.Result.Diagnostics, d => d.Id == "XVA001" && d.GetMessage().Contains("Secret", StringComparison.Ordinal));
		Assert.DoesNotContain("Secret", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void ValidatorWithoutPublicConstructor_ReportsXVA001()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation;

			public sealed class OrderRule : Validator<Order>
			{
				private OrderRule() { }
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		Assert.Contains(run.Result.Diagnostics, d => d.Id == "XVA001" && d.GetMessage().Contains("public constructor", StringComparison.Ordinal));
		Assert.DoesNotContain("OrderRule>", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void GenericValidator_ReportsXVA002()
	{
		GeneratorRun run = RunApplication(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation;

			public sealed class AnyRule<T> : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		Assert.Contains(run.Result.Diagnostics, d => d.Id == "XVA002" && d.GetMessage().Contains("AnyRule", StringComparison.Ordinal));
		Assert.DoesNotContain(run.Result.Diagnostics, d => d.Id == "XVA004");
	}

	[Fact]
	public void GenericReplacingValidator_ReplacesTheAttributeValidatorOfItsClosedType()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Range(1, 9)] public int Rank { get; set; }
			}

			[ReplacesAttributeValidation]
			public sealed class AnyRule<T> : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		Assert.DoesNotContain("AddXValidator<global::App.Order, global::System.ComponentModel.DataAnnotations.Generated.", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void ExcludedCompositeValidator_DoesNotCountAsValidating()
	{
		GeneratorRun run = RunApplication(Usings + """
			namespace App;

			public sealed class ExcludeFromRegistrationAttribute : System.Attribute;

			public sealed class Order : IRequiresValidation;

			[ExcludeFromRegistration]
			public sealed class Composite : ICompositeValidator<Order>
			{
				public IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		Assert.Single(run.Result.Diagnostics, d => d.Id == "XVA004");
	}

	[Fact]
	public void RuleLessGenericType_DoesNotReportXVA004()
	{
		GeneratorRun run = RunApplication(Usings + """
			namespace App;

			public sealed class Box<T> : IRequiresValidation;
			""", "App");

		Assert.DoesNotContain(run.Result.Diagnostics, d => d.Id == "XVA004");
	}

	[Fact]
	public void RuleLessPrivateNestedType_DoesNotReportXVA004()
	{
		GeneratorRun run = RunApplication(Usings + """
			namespace App;

			public static class Holder
			{
				private sealed class Hidden : IRequiresValidation;
			}
			""", "App");

		Assert.DoesNotContain(run.Result.Diagnostics, d => d.Id == "XVA004");
	}

	[Fact]
	public void PositionalRecordParameterAttribute_ReportsXVA004WithThePropertyHint()
	{
		GeneratorRun run = RunApplication(Usings + """
			namespace App;

			public sealed record R([Required] string Name) : IRequiresValidation;
			""", "App");

		Diagnostic diagnostic = Assert.Single(run.Result.Diagnostics, d => d.Id == "XVA004");
		Assert.Contains("[property:", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public void GenericValidatedTypeWithRules_ReportsXVA002()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Box<T> : IRequiresValidation
			{
				[Required] public T? Value { get; set; }
			}
			""", "App");

		Assert.Contains(run.Result.Diagnostics, d => d.Id == "XVA002" && d.GetMessage().Contains("Box", StringComparison.Ordinal));
	}

	[Fact]
	public void Executable_GetsAnEmptyMethod_LibraryWithoutValidatorsGetsNothing()
	{
		const string empty = Usings + "namespace App { public static class Program { public static void Main() { } } }";

		GeneratorRun library = Run(empty, "Lib");
		GeneratorRun executable = Run(empty, "Exe", OutputKind.ConsoleApplication);

		Assert.Empty(library.Result.GeneratedTrees);
		Assert.Contains("AddXExeValidators", executable.Output, StringComparison.Ordinal);
		Assert.Empty(executable.Errors);
	}

	[Fact]
	public void TwoLibraries_OneConsumer_Compiles()
	{
		static string Library(string name) => Usings + $$"""
			namespace {{name}};

			public sealed class Order : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}
			""";

		GeneratorRun a = Run(Library("LibA"), "LibA");
		GeneratorRun b = Run(Library("LibB"), "LibB");
		GeneratorRun consumer = Run(Usings + """
			namespace Host;

			public static class Startup
			{
				public static void Configure(Microsoft.Extensions.DependencyInjection.IServiceCollection services) =>
					Microsoft.Extensions.DependencyInjection.LibBValidatorRegistrations.AddXLibBValidators(
						Microsoft.Extensions.DependencyInjection.LibAValidatorRegistrations.AddXLibAValidators(services));
			}
			""", "Host", OutputKind.DynamicallyLinkedLibrary, a.Compilation.ToMetadataReference(), b.Compilation.ToMetadataReference());

		Assert.Empty(consumer.Errors);
	}

	[Fact] // [Obsolete]/[Experimental] validated types and validators: the generated files disable their ids
	public void ObsoleteAndExperimentalTypes_AreRegisteredWithTheirIdsSuppressed()
	{
		GeneratorRun run = Run(Usings + """
			namespace Legacy;

			[Obsolete("v2")]
			public sealed class Order : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}

			public sealed class Ticket : IRequiresValidation { }

			[System.Diagnostics.CodeAnalysis.Experimental("XPEXP30")]
			public sealed class TicketValidator : Validator<Ticket>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Ticket instance) => [];
			}
			""", "Legacy");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain(run.Compilation.GetDiagnostics(), diagnostic =>
			diagnostic.Severity >= DiagnosticSeverity.Warning
			&& diagnostic.Location.SourceTree is { } tree
			&& run.Result.GeneratedTrees.Contains(tree));
		string registration = run.Result.GeneratedTrees.Single(tree => tree.FilePath.EndsWith("ValidatorRegistrations.g.cs", StringComparison.Ordinal)).ToString();
		Assert.Contains("global::Legacy.TicketValidator", registration, StringComparison.Ordinal);
		Assert.Contains("OrderAttributeValidator", registration, StringComparison.Ordinal);
	}

	[Fact] // an error-form [Obsolete] validated type (CS0619) is reported, not written
	public void ErrorFormObsoleteValidatedType_ReportsXVA001()
	{
		GeneratorRun run = Run(Usings + """
			namespace Gone;

			[Obsolete("gone", true)]
			public sealed class Order : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}
			""", "Gone");

		Assert.Empty(run.Errors);
		Diagnostic skipped = Assert.Single(run.Result.Diagnostics, diagnostic => diagnostic.Id == "XVA001");
		Assert.Contains("[Obsolete] as an error", skipped.GetMessage(), StringComparison.Ordinal);
	}

	[Fact] // My.App and MyApp both generate MyAppValidatorRegistrations
	public void ReferencedAssemblyWithTheSameIdentifier_ReportsXGN001()
	{
		static string Library(string name) => Usings + $$"""
			namespace {{name}};

			public sealed class Order : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}
			""";

		GeneratorRun library = Run(Library("Twin"), "Twin.Lib");
		GeneratorRun app = Run(Library("Other"), "TwinLib", OutputKind.DynamicallyLinkedLibrary, library.Compilation.ToMetadataReference());

		Diagnostic collision = Assert.Single(app.Result.Diagnostics, diagnostic => diagnostic.Id == "XGN001");
		Assert.Contains("Twin.Lib", collision.GetMessage(), StringComparison.Ordinal);
		Assert.Contains("TwinLibValidatorRegistrations", collision.GetMessage(), StringComparison.Ordinal);
	}

	[Fact] // typeof(X<>) is writable C#, not an unbuildable argument
	public void UnboundGenericTypeof_IsRebuilt()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class TypeRuleAttribute(Type type) : ValidationAttribute
			{
				public Type Type { get; } = type;
				public override bool IsValid(object? value) => true;
			}

			public sealed class Order : IRequiresValidation
			{
				[TypeRule(typeof(List<>))] public string? Name { get; set; }
				[TypeRule(typeof(Dictionary<,>))] public string? Code { get; set; }
			}
			""", "App");

		AssertClean(run);
		Assert.DoesNotContain(run.Result.Diagnostics, d => d.Id == "XVA003");
		Assert.Contains("typeof(global::System.Collections.Generic.List<>)", run.Output, StringComparison.Ordinal);
		Assert.Contains("typeof(global::System.Collections.Generic.Dictionary<,>)", run.Output, StringComparison.Ordinal);
	}

	[Fact] // a private type whose rules are all inherited is reported
	public void PrivateTypeWithInheritedRules_ReportsXVA001()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public class Base : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}

			public static class Holder
			{
				private sealed class Derived : Base;
			}
			""", "App");

		Assert.Contains(run.Result.Diagnostics, d => d.Id == "XVA001" && d.GetMessage().Contains("Derived", StringComparison.Ordinal));
	}

	[Fact] // a [Display] the generated code cannot rebuild is reported, not replaced by the property name
	public void UnbuildableDisplay_ReportsXVA003()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public static class Holder
			{
				private static class Names
				{
					public static string Label => "Label";
				}

				public sealed class Order : IRequiresValidation
				{
					[Required, Display(Name = "Label", ResourceType = typeof(Names))] public string? Name { get; set; }
				}
			}
			""", "App");

		Assert.Contains(run.Result.Diagnostics, d => d.Id == "XVA003" && d.GetMessage().Contains("DisplayAttribute", StringComparison.Ordinal));
	}

	[Fact] // an inherited unbuildable attribute is reported on each derived type, where it is declared
	public void InheritedUnbuildableAttribute_IsReportedAtEachDerivedType()
	{
		CSharpCompilation library = Compile(Usings + """
			namespace Lib;

			public sealed class OddAttribute : ValidationAttribute
			{
				internal OddAttribute() { }
				public override bool IsValid(object? value) => true;
			}

			public abstract class Base : IRequiresValidation
			{
				[Odd] public string? Name { get; set; }
			}
			""", "Lib");

		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class First : Lib.Base;
			public sealed class Second : Lib.Base;
			""", "App", library.ToMetadataReference());

		Diagnostic[] reported = [.. run.Result.Diagnostics.Where(d => d.Id == "XVA003")];
		Assert.Equal(2, reported.Length);
		// Each at its derived type (lines of First and Second), not twice at the library's attribute.
		Assert.Equal([6, 7], reported.Select(diagnostic => diagnostic.Location.GetLineSpan().StartLinePosition.Line).Order());
	}

	[Fact] // the generated code does not raise the CS0618 the user suppressed at the attribute
	public void ObsoleteAttributeConstructor_GeneratedCodeIsWarningFree()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class OldAttribute : ValidationAttribute
			{
				[Obsolete("old")] public OldAttribute() { }
				public override bool IsValid(object? value) => true;
			}

			public sealed class Order : IRequiresValidation
			{
			#pragma warning disable CS0618
				[Old] public string? Name { get; set; }
			#pragma warning restore CS0618
			}
			""", "App");

		AssertClean(run);
	}

	[Fact]
	public void UnrelatedEdit_KeepsOutputCached()
	{
		CSharpCompilation compilation = Compile(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}

			public sealed class OrderRule : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}

			public sealed class Bare : IRequiresValidation;

			public sealed class BareRule : Validator<Bare>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Bare instance) => [];
			}

			public sealed class Box<T> : IRequiresValidation;

			public sealed class ExcludeFromRegistrationAttribute : System.Attribute;

			public sealed class Plain : IRequiresValidation;

			[ExcludeFromRegistration]
			public sealed class PlainRules : Validator<Plain>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Plain instance) => [];
			}
			""", "App");
		GeneratorDriver driver = CSharpGeneratorDriver.Create(
			[new ValidatorGenerator().AsSourceGenerator()],
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
		driver = driver.RunGenerators(compilation);

		CSharpCompilation edited = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(
			"namespace Other; public sealed class Unrelated : System.IDisposable { public void Dispose() { } }"));
		GeneratorRunResult result = driver.RunGenerators(edited).GetRunResult().Results[0];

		IncrementalGeneratorRunStep[] outputs = [.. result.TrackedOutputSteps.SelectMany(step => step.Value)];
		Assert.NotEmpty(outputs);
		Assert.All(
			outputs.SelectMany(step => step.Outputs),
			output => Assert.True(
				output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
				$"output step was {output.Reason}"));
	}

	[Fact]
	public void PartialType_SplitAcrossFiles_GetsOneValidator()
	{
		GeneratorRun run = Run(
			[
				Usings + "namespace App; public sealed partial class Order : IRequiresValidation { [Required] public string? Name { get; set; } }",
				Usings + "namespace App; public sealed partial class Order : IDisposable { [Range(1, 9)] public int Rank { get; set; } public void Dispose() { } }",
			],
			"App");

		AssertClean(run);
		Assert.Single(run.Result.GeneratedTrees, tree => tree.FilePath.EndsWith("App_OrderAttributeValidator.AttributeValidator.g.cs", StringComparison.Ordinal));
		Assert.Contains("instance.Rank", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void NamesThatWouldCollide_GetDistinctValidators()
	{
		GeneratorRun run = Run(Usings + """
			namespace A
			{
				public sealed class B_C : IRequiresValidation { [Required] public string? Name { get; set; } }
			}

			namespace A_B
			{
				public sealed class C : IRequiresValidation { [Required] public string? Name { get; set; } }
			}
			""", "App");

		AssertClean(run);
		Assert.Contains("class A_B__CAttributeValidator", run.Output, StringComparison.Ordinal);
		Assert.Contains("class A__B_CAttributeValidator", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void KeywordNamedProperty_Compiles()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Required] public string? @class { get; set; }
			}
			""", "App");

		AssertClean(run);
		Assert.Contains("instance.@class", run.Output, StringComparison.Ordinal);
	}

	/// <summary>No error anywhere and no warning in the generated code (consumers build with warnings as errors).</summary>
	private static void AssertClean(GeneratorRun run)
	{
		Assert.Empty(run.Errors);
		Assert.DoesNotContain(
			run.Compilation.GetDiagnostics(),
			diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning
				&& diagnostic.Location.SourceTree is { } tree
				&& run.Result.GeneratedTrees.Contains(tree));
	}

	private sealed record GeneratorRun(Compilation Compilation, GeneratorDriverRunResult Result)
	{
		public string Output => string.Join("\n", Result.GeneratedTrees.Select(tree => tree.GetText().ToString()));

		public IReadOnlyList<Diagnostic> Errors =>
			[.. Result.Diagnostics.Concat(Compilation.GetDiagnostics()).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)];
	}

	[Fact]
	public void ExcludedValidator_IsNotRegistered()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class ExcludeFromRegistrationAttribute : System.Attribute;

			public sealed class Order : IRequiresValidation
			{
				public string? Name { get; set; }
			}

			public sealed class OrderRule : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}

			[ExcludeFromRegistration]
			public sealed class HiddenRule : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		Assert.Empty(run.Errors);
		Assert.Contains("AddXValidator<global::App.Order, global::App.OrderRule>(services);", run.Output, StringComparison.Ordinal);
		Assert.DoesNotContain("global::App.HiddenRule", run.Output, StringComparison.Ordinal);
	}

	private const string RequestLibrary = Usings + """
		namespace Contracts;

		public sealed class CreateOrder : IRequiresValidation
		{
			public string? Name { get; set; }
		}
		""";

	private const string RequestValidator = """

		internal sealed class CreateOrderRule : Validator<Contracts.CreateOrder>
		{
			public override IReadOnlyCollection<ValidationResult> Validate(Contracts.CreateOrder instance) => [];
		}
		""";

	[Fact] // a referenced or referencing project may validate it: the library indexes it for the application
	public void Library_ValidatedTypeWithoutValidator_DoesNotReportXVA004()
	{
		GeneratorRun library = Run(RequestLibrary, "Contracts");

		Assert.Empty(library.Errors);
		Assert.Contains(
			"[assembly: global::System.Reflection.AssemblyMetadata(\"Xpandables.Validations.Unvalidated\", \"global::Contracts.CreateOrder\")]",
			library.Output,
			StringComparison.Ordinal);
	}

	[Fact] // the validator is internal: only the index of its library tells the application it exists
	public void Application_ValidatorInAnotherLibrary_DoesNotReportXVA004()
	{
		MetadataReference contracts = Image(Run(RequestLibrary, "Contracts"));
		MetadataReference validators = Image(Run(Usings + "namespace Validators;" + RequestValidator, "Validators", contracts));

		GeneratorRun application = RunApplication(Usings + "namespace App;", "App", contracts, validators);

		Assert.Empty(application.Errors);
	}

	[Fact]
	public void ValidatingApplication_ReferencingTheRequestLibraryOnly_ReportsXVA004()
	{
		MetadataReference contracts = Image(Run(RequestLibrary, "Contracts"));

		GeneratorRun application = RunApplication(Usings + "namespace App;", "App", contracts);

		Diagnostic diagnostic = Assert.Single(application.Result.Diagnostics, d => d.Id == "XVA004");
		Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
		Assert.Equal(Location.None, diagnostic.Location);
		Assert.StartsWith("'Contracts.CreateOrder', declared in Contracts,", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public void Application_OwnValidatorOfAnImportedRequest_DoesNotReportXVA004()
	{
		MetadataReference contracts = Image(Run(RequestLibrary, "Contracts"));

		GeneratorRun application = RunApplication(Usings + "namespace App;" + RequestValidator, "App", contracts);

		Assert.Empty(application.Errors);
	}

	[Fact]
	public void ValidatorResolvedAtRuntime_IsReportedNeitherInTheLibraryNorInTheApplication()
	{
		GeneratorRun library = Run(Usings + """
			namespace Contracts;

			[ValidatorResolvedAtRuntime]
			public sealed class CreateOrder : IRequiresValidation;
			""", "Contracts");

		GeneratorRun application = RunApplication(Usings + """
			namespace App;

			[ValidatorResolvedAtRuntime]
			public sealed class Local : IRequiresValidation;
			""", "App", Image(library));

		Assert.Empty(library.Errors);
		Assert.DoesNotContain("Xpandables.Validations.Unvalidated", library.Output, StringComparison.Ordinal);
		Assert.Empty(application.Errors);
	}

	[Fact] // one diagnostic per type, ordinal by assembly then type, whatever the order of the references
	public void Application_ReportsImportedTypesInADeterministicOrder()
	{
		MetadataReference zeta = Image(Run(Usings + """
			namespace Zeta;

			public sealed class B : IRequiresValidation;
			public sealed class A : IRequiresValidation;
			""", "Zeta"));
		MetadataReference alpha = Image(Run(Usings + "namespace Alpha; public sealed class C : IRequiresValidation;", "Alpha"));

		string[] Messages() => [.. RunApplication(Usings + "namespace App;", "App", zeta, alpha).Result.Diagnostics
			.Where(d => d.Id == "XVA004")
			.Select(d => d.GetMessage())];

		string[] first = Messages();
		Assert.Equal(first, Messages());
		Assert.Collection(
			first,
			message => Assert.StartsWith("'Alpha.C', declared in Alpha,", message, StringComparison.Ordinal),
			message => Assert.StartsWith("'Zeta.A', declared in Zeta,", message, StringComparison.Ordinal),
			message => Assert.StartsWith("'Zeta.B', declared in Zeta,", message, StringComparison.Ordinal));
	}

	[Theory] // the request project registers its attribute validator, the domain project its replacing validator
	[InlineData(true)]
	[InlineData(false)]
	public void ReplacingValidator_InAProjectReferencingTheRequest_IsTheOnlyOneRegistered(bool requestFirst)
	{
		GeneratorRun contracts = Run(Usings + """
			namespace Contracts;

			public sealed class CreateOrder : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}
			""", "Contracts");
		GeneratorRun domain = Run(Usings + """
			namespace Domain;

			[ReplacesAttributeValidation]
			internal sealed class CreateOrderRules : Validator<Contracts.CreateOrder>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Contracts.CreateOrder instance) => [];
			}
			""", "Domain", Image(contracts));

		System.Runtime.Loader.AssemblyLoadContext context = new(nameof(ReplacingValidator_InAProjectReferencingTheRequest_IsTheOnlyOneRegistered), isCollectible: true);
		try
		{
			Assembly request = context.LoadFromStream(new MemoryStream(Bytes(contracts)));
			Assembly rules = context.LoadFromStream(new MemoryStream(Bytes(domain)));

			ServiceCollection services = new();
			void Register(Assembly assembly) => assembly
				.GetType($"Microsoft.Extensions.DependencyInjection.{assembly.GetName().Name}ValidatorRegistrations", throwOnError: true)!
				.GetMethod($"AddX{assembly.GetName().Name}Validators")!
				.Invoke(null, [services]);

			Register(requestFirst ? request : rules);
			Register(requestFirst ? rules : request);

			Type validator = typeof(IValidator<>).MakeGenericType(request.GetType("Contracts.CreateOrder", throwOnError: true)!);
			ServiceDescriptor registered = Assert.Single(services, descriptor => descriptor.ServiceType == validator);
			Assert.Equal("Domain.CreateOrderRules", registered.ImplementationType?.FullName);
		}
		finally
		{
			context.Unload();
		}
	}

	/// <summary>The emitted assembly, as a build references it: its internal types are not imported.</summary>
	private static MetadataReference Image(GeneratorRun run) => MetadataReference.CreateFromImage(Bytes(run));

	private static byte[] Bytes(GeneratorRun run)
	{
		using MemoryStream stream = new();
		Microsoft.CodeAnalysis.Emit.EmitResult result = run.Compilation.Emit(stream);
		Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
		return stream.ToArray();
	}

	private const string Client = Usings + "namespace Client;";

	private const string UnrelatedValidator = """

		public sealed class Ping : IRequiresValidation;

		internal sealed class PingRule : Validator<Ping>
		{
			public override IReadOnlyCollection<ValidationResult> Validate(Ping instance) => [];
		}
		""";

	[Fact] // a client that only sends the shared requests never validates them: nothing would throw
	public void Client_ReferencingOnlyTheRequests_IsNotChecked()
	{
		MetadataReference contracts = Image(Run(RequestLibrary, "Contracts"));

		GeneratorRun client = RunClient(Client, "Client", null, contracts);

		Assert.Empty(client.Errors);
	}

	[Fact]
	public void Application_DeclaringAValidator_IsChecked()
	{
		MetadataReference contracts = Image(Run(RequestLibrary, "Contracts"));

		GeneratorRun application = RunClient(Usings + "namespace App;" + UnrelatedValidator, "App", null, contracts);

		Assert.Single(application.Result.Diagnostics, d => d.Id == "XVA004" && d.GetMessage().StartsWith("'Contracts.CreateOrder'", StringComparison.Ordinal));
	}

	[Fact] // the validator is internal: the index of its project says it validates
	public void Application_ReferencingAProjectWithAValidator_IsChecked()
	{
		MetadataReference contracts = Image(Run(RequestLibrary, "Contracts"));
		MetadataReference domain = Image(Run(Usings + "namespace Domain;" + UnrelatedValidator, "Domain"));

		GeneratorRun application = RunClient(Client, "Client", null, contracts, domain);

		Assert.Single(application.Result.Diagnostics, d => d.Id == "XVA004" && d.GetMessage().StartsWith("'Contracts.CreateOrder'", StringComparison.Ordinal));
	}

	[Fact] // its endpoint filters validate the requests
	public void Application_ReferencingAspNetCoreNet_IsChecked()
	{
		MetadataReference contracts = Image(Run(RequestLibrary, "Contracts"));
		MetadataReference endpoints = Image(Run("namespace Endpoints { public static class Marker; }", "Xpandables.AspNetCore.Net"));

		GeneratorRun application = RunClient(Client + "\npublic static class Uses { public static System.Type T => typeof(Endpoints.Marker); }", "Client", null, contracts, endpoints);

		Assert.Single(application.Result.Diagnostics, d => d.Id == "XVA004");
	}

	[Fact]
	public void Property_ForcesTheCheckEitherWay()
	{
		MetadataReference contracts = Image(Run(RequestLibrary, "Contracts"));

		GeneratorRun forcedOn = RunClient(Client, "Client", "true", contracts);
		GeneratorRun forcedOff = RunClient(Usings + "namespace App;" + UnrelatedValidator, "App", "False", contracts);
		GeneratorRun library = Run(RequestLibrary, "Contracts", OutputKind.DynamicallyLinkedLibrary, "true");

		Assert.Single(forcedOn.Result.Diagnostics, d => d.Id == "XVA004");
		Assert.Empty(forcedOff.Errors);
		Assert.Single(library.Result.Diagnostics, d => d.Id == "XVA004");
	}

	/// <summary>A validating application (<c>XpandablesValidationCheck=true</c>): where XVA004 is checked.</summary>
	private static GeneratorRun RunApplication(string source, string assemblyName, params MetadataReference[] references) =>
		RunClient(source, assemblyName, "true", references);

	/// <summary>An application, with the <c>XpandablesValidationCheck</c> property set to <paramref name="check"/> or unset.</summary>
	private static GeneratorRun RunClient(string source, string assemblyName, string? check, params MetadataReference[] references) =>
		Run(source + "\ninternal static class EntryPoint { private static void Main() { } }\n", assemblyName, OutputKind.ConsoleApplication, check, references);

	private static GeneratorRun Run(string source, string assemblyName, params MetadataReference[] references) =>
		Run(source, assemblyName, OutputKind.DynamicallyLinkedLibrary, references);

	private static GeneratorRun Run(string source, string assemblyName, OutputKind kind, params MetadataReference[] references) =>
		Run(source, assemblyName, kind, null, references);

	private static GeneratorRun Run(string source, string assemblyName, OutputKind kind, string? check, params MetadataReference[] references)
	{
		CSharpCompilation compilation = Compile(source, assemblyName, references).WithOptions(new CSharpCompilationOptions(kind, nullableContextOptions: NullableContextOptions.Enable));
		GeneratorDriver driver = CSharpGeneratorDriver.Create([new ValidatorGenerator().AsSourceGenerator()], optionsProvider: new CheckOptions(check))
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
		return new GeneratorRun(output, driver.GetRunResult());
	}

	/// <summary>The MSBuild property <c>XpandablesValidationCheck</c>, as the compiler sees it.</summary>
	private sealed class CheckOptions(string? check) : Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptionsProvider
	{
		public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GlobalOptions { get; } = new Values(check);

		public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GetOptions(SyntaxTree tree) => new Values(null);

		public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GetOptions(AdditionalText textFile) => new Values(null);

		private sealed class Values(string? check) : Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions
		{
			public override bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? value)
			{
				value = key == "build_property.XpandablesValidationCheck" ? check : null;
				return value is not null;
			}
		}
	}

	private static GeneratorRun Run(string[] sources, string assemblyName)
	{
		CSharpCompilation compilation = Compile(sources, assemblyName);
		GeneratorDriver driver = CSharpGeneratorDriver.Create(new ValidatorGenerator())
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
		return new GeneratorRun(output, driver.GetRunResult());
	}

	private static CSharpCompilation Compile(string source, string assemblyName, params MetadataReference[] references) =>
		Compile([source], assemblyName, references);

	private static CSharpCompilation Compile(string[] sources, string assemblyName, params MetadataReference[] references) =>
		CSharpCompilation.Create(
			assemblyName,
			[.. sources.Select(source => CSharpSyntaxTree.ParseText(source, path: $"File{Array.IndexOf(sources, source)}.cs"))],
			[.. GetReferences(), .. references],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

	private static MetadataReference[] GetReferences()
	{
		var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var refs = new List<MetadataReference>();

		void Add(string? path)
		{
			if (!string.IsNullOrEmpty(path) && paths.Add(path))
			{
				refs.Add(MetadataReference.CreateFromFile(path));
			}
		}

		Add(typeof(object).Assembly.Location);
		Add(typeof(IServiceCollection).Assembly.Location);
		Add(typeof(ServiceCollection).Assembly.Location);
		Add(typeof(IRequiresValidation).Assembly.Location);
		Add(typeof(ValidationAttribute).Assembly.Location);

		foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
		{
			if (!assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
			{
				Add(assembly.Location);
			}
		}

		foreach (string name in new[] { "netstandard", "System.Runtime", "System.ComponentModel", "System.ComponentModel.Primitives" })
		{
			try
			{
				Add(Assembly.Load(name).Location);
			}
			catch (FileNotFoundException)
			{
			}
		}

		return [.. refs];
	}
}
