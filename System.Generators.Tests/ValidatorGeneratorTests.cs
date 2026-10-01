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

		Assert.Empty(run.Errors);
		Assert.Contains(
			"internal sealed class App_OrderAttributeValidator(global::System.IServiceProvider services) : global::System.ComponentModel.DataAnnotations.Validator<global::App.Order>",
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

		Assert.Empty(run.Errors);
		Assert.Contains("App_ShapesAttributeValidator", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void TypeWithoutRules_GetsNothing()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Plain : IRequiresValidation
			{
				public string? Name { get; set; }
			}
			""", "App");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain("AttributeValidator", run.Output, StringComparison.Ordinal);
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
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation;

			public sealed class AnyRule<T> : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		Assert.Contains(run.Result.Diagnostics, d => d.Id == "XVA002" && d.GetMessage().Contains("AnyRule", StringComparison.Ordinal));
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

	private sealed record GeneratorRun(Compilation Compilation, GeneratorDriverRunResult Result)
	{
		public string Output => string.Join("\n", Result.GeneratedTrees.Select(tree => tree.GetText().ToString()));

		public IReadOnlyList<Diagnostic> Errors =>
			[.. Result.Diagnostics.Concat(Compilation.GetDiagnostics()).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)];
	}

	private static GeneratorRun Run(string source, string assemblyName, params MetadataReference[] references) =>
		Run(source, assemblyName, OutputKind.DynamicallyLinkedLibrary, references);

	private static GeneratorRun Run(string source, string assemblyName, OutputKind kind, params MetadataReference[] references)
	{
		CSharpCompilation compilation = Compile(source, assemblyName, references).WithOptions(new CSharpCompilationOptions(kind, nullableContextOptions: NullableContextOptions.Enable));
		GeneratorDriver driver = CSharpGeneratorDriver.Create(new ValidatorGenerator())
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
		return new GeneratorRun(output, driver.GetRunResult());
	}

	private static CSharpCompilation Compile(string source, string assemblyName, params MetadataReference[] references) =>
		CSharpCompilation.Create(
			assemblyName,
			[CSharpSyntaxTree.ParseText(source)],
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
