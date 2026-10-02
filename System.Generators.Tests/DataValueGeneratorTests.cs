namespace System.Generators.Tests;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Data;
using System.Data.Common;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

public sealed class DataValueGeneratorTests
{
	private const string Usings = """
		using System;
		using System.Collections.Generic;
		using System.Data;

		""";

	private const string Registrations = "DataValues.Registrations.g.cs";

	[Fact]
	public void RecordStruct_Registers()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataValue]
			public readonly record struct OrderId(Guid Value);
			""");

		Assert.Empty(run.Errors);
		Assert.Empty(run.Diagnostics);
		Assert.Contains(
			"global::System.Data.DataValues.Register<global::App.OrderId, global::System.Guid>(static value => value.Value, static primitive => new global::App.OrderId(primitive), \"Value\");",
			run.Source(Registrations));
		Assert.Contains("[global::System.Runtime.CompilerServices.ModuleInitializer]", run.Source(Registrations));
	}

	[Fact]
	public void FactoryForm_Registers()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataValue]
			public sealed class Email
			{
				private Email(string address) => Address = address;

				public string Address { get; }

				public static Email From(string address) => new(address);
			}
			""");

		Assert.Empty(run.Errors);
		Assert.Contains(
			"global::System.Data.DataValues.Register<global::App.Email, string>(static value => value.Address, static primitive => global::App.Email.From(primitive), \"Address\");",
			run.Source(Registrations));
	}

	[Fact]
	public void AssemblyForm_Registers()
	{
		GeneratorRun run = Run(Usings + """
			[assembly: DataValue(typeof(Lib.Code))]

			namespace Lib;

			public readonly record struct Code(int Value);
			""");

		Assert.Empty(run.Errors);
		Assert.Contains("Register<global::Lib.Code, int>(", run.Source(Registrations));
	}

	public static TheoryData<string, string> Invalid => new()
	{
		{ "XDV001", "[DataValue] public sealed class NoCtor { public Guid Value { get; } }" },
		{ "XDV002", "[DataValue] public sealed record Many(List<int> Value);" },
		{ "XDV003", "[DataValue] public readonly record struct Generic<T>(int Value);" },
	};

	[Theory]
	[MemberData(nameof(Invalid))]
	public void Diagnostics(string id, string declaration)
	{
		GeneratorRun run = Run(Usings + "namespace App;\n\n" + declaration);

		Assert.Contains(run.Diagnostics, diagnostic => diagnostic.Id == id);
		Assert.DoesNotContain(Registrations, run.HintNames);
	}

	[Fact]
	public void ValueWrappingValue_Xdv002()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataValue]
			public readonly record struct Inner(int Value);

			[DataValue]
			public readonly record struct Outer(Inner Value);
			""");

		Assert.Contains(run.Diagnostics, diagnostic => diagnostic.Id == "XDV002" && diagnostic.GetMessage().Contains("App.Outer", StringComparison.Ordinal));
		Assert.Contains("Register<global::App.Inner, int>(", run.Source(Registrations));
		Assert.DoesNotContain("global::App.Outer", run.Source(Registrations));
	}

	[Fact]
	public void NullablePrimitive_NoWarningsInGeneratedCode()
	{
		CSharpCompilation compilation = Compile(Usings + """
			namespace App;

			[DataValue]
			public sealed record Email(string? Value);

			[DataRecord]
			public sealed class Contact
			{
				public int Id { get; set; }

				public Email? Mail { get; set; }

				[System.ComponentModel.DataAnnotations.Schema.DatabaseGenerated(System.ComponentModel.DataAnnotations.Schema.DatabaseGeneratedOption.Computed)]
				public Email? Alias { get; set; }
			}
			""");
		_ = CSharpGeneratorDriver.Create(new DataValueGenerator(), new DataRecordGenerator())
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);

		Assert.Empty(output.GetDiagnostics().Where(diagnostic =>
			diagnostic.Severity >= DiagnosticSeverity.Warning
			&& diagnostic.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == true));
	}

	[Fact]
	public void NoAttribute_NothingEmitted() =>
		Assert.Empty(Run(Usings + "namespace App; public readonly record struct OrderId(Guid Value);").Sources);

	[Fact]
	public void UnchangedInput_IsCached()
	{
		CSharpCompilation compilation = Compile(Usings + """
			namespace App;

			[DataValue]
			public readonly record struct OrderId(Guid Value);
			""");
		GeneratorDriver driver = CSharpGeneratorDriver.Create(
			[new DataValueGenerator().AsSourceGenerator()],
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
		driver = driver.RunGenerators(compilation);

		CSharpCompilation edited = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("namespace Other; public sealed class Unrelated { }"));
		GeneratorRunResult result = driver.RunGenerators(edited).GetRunResult().Results[0];

		IncrementalGeneratorRunStep[] steps = [.. result.TrackedSteps["DataValueTypes"], .. result.TrackedOutputSteps.SelectMany(step => step.Value)];
		Assert.NotEmpty(steps);
		Assert.All(
			steps.SelectMany(step => step.Outputs),
			output => Assert.True(
				output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
				$"step output was {output.Reason}"));
	}

	[Fact] // an [Experimental] value type: the registration disables its id
	public void ExperimentalValue_RegistersWithoutErrors()
	{
		GeneratorRun run = Run("#pragma warning disable XPX001\n" + Usings + """
			namespace App;

			[System.Diagnostics.CodeAnalysis.Experimental("XPX001")]
			[DataValue]
			public readonly record struct TrialId(Guid Value);
			""");

		Assert.Empty(run.Errors);
		Assert.Contains("#pragma warning disable XPX001", run.Source(Registrations), StringComparison.Ordinal);
	}

	[Fact] // a value whose constructor is [Obsolete] as an error cannot be built by generated code: XDV003
	public void ErrorObsoleteWrapMember_ReportsXDV003()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataValue]
			public readonly struct OrderId
			{
				[System.Obsolete("gone", true)]
				public OrderId(Guid value) => Value = value;

				public Guid Value { get; }
			}
			""");

		Assert.Contains(run.Diagnostics, diagnostic => diagnostic.Id == "XDV003" && diagnostic.GetMessage().Contains("[Obsolete] as an error", StringComparison.Ordinal));
		Assert.DoesNotContain(Registrations, run.HintNames);
	}

	[Fact] // an error-form [Obsolete] value type cannot be referenced: XDV003
	public void ErrorObsoleteValue_ReportsXDV003()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[System.Obsolete("gone", true)]
			[DataValue]
			public readonly record struct GoneId(Guid Value);
			""");

		Assert.Contains(run.Diagnostics, diagnostic => diagnostic.Id == "XDV003" && diagnostic.GetMessage().Contains("[Obsolete] as an error", StringComparison.Ordinal));
		Assert.DoesNotContain(Registrations, run.HintNames);
	}

	private sealed record GeneratorRun(
		ImmutableArray<GeneratedSourceResult> Sources,
		ImmutableArray<Diagnostic> Diagnostics,
		ImmutableArray<Diagnostic> Errors)
	{
		public IEnumerable<string> HintNames => Sources.Select(source => source.HintName);

		public string Source(string hintName) => Sources.Single(source => source.HintName == hintName).SourceText.ToString();
	}

	/// <summary>Runs the generator and compiles its output: <see cref="GeneratorRun.Errors"/> are the compilation errors.</summary>
	private static GeneratorRun Run(string source)
	{
		CSharpCompilation compilation = Compile(source);
		GeneratorDriver driver = CSharpGeneratorDriver.Create(new DataValueGenerator())
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
		GeneratorRunResult result = driver.GetRunResult().Results[0];

		return new GeneratorRun(
			result.GeneratedSources,
			result.Diagnostics,
			[.. output.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)]);
	}

	private static CSharpCompilation Compile(string source) =>
		CSharpCompilation.Create(
			"App",
			[CSharpSyntaxTree.ParseText(source)],
			References(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

	private static MetadataReference[] References()
	{
		string runtimeDirectory = System.IO.Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		IEnumerable<string> paths = new[]
		{
			typeof(object).Assembly.Location,
			typeof(DataValues).Assembly.Location,
			typeof(DbDataReader).Assembly.Location,
			typeof(System.ComponentModel.DataAnnotations.Schema.TableAttribute).Assembly.Location,
			System.IO.Path.Combine(runtimeDirectory, "System.Runtime.dll"),
			System.IO.Path.Combine(runtimeDirectory, "System.Collections.dll"),
			System.IO.Path.Combine(runtimeDirectory, "netstandard.dll"),
		}.Distinct(StringComparer.OrdinalIgnoreCase);

		return [.. paths.Select(path => MetadataReference.CreateFromFile(path))];
	}
}
