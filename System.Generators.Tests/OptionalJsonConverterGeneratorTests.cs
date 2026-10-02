namespace System.Generators.Tests;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Optionals;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

public sealed class OptionalJsonConverterGeneratorTests
{
	private const string Usings = """
		using System;
		using System.Collections.Generic;
		using System.Optionals;
		using System.Text.Json.Serialization;

		""";

	private const string Registrations = "OptionalJsonConverters.Registrations.g.cs";

	private const string Money = "public readonly record struct Money(decimal Amount);\n";

	[Fact]
	public void PropertyFieldParameterReturnLocal_Register()
	{
		GeneratorRun run = Run(Usings + "namespace App;\n" + Money + """
			public sealed class Uses
			{
				public Optional<Money> Property { get; set; }
				private Optional<Money> _field;
				public Optional<Money> Method(Optional<Money> parameter)
				{
					Optional<Money> local = parameter;
					_field = local;
					return _field;
				}
			}
			""");

		Assert.Empty(run.Errors);
		string output = run.Source(Registrations);
		Assert.Single(output.Split('\n'), line => line.Contains("Register<global::App.Money>();", StringComparison.Ordinal));
		Assert.Contains("[global::System.Runtime.CompilerServices.ModuleInitializer]", output, StringComparison.Ordinal);
	}

	[Fact]
	public void JsonSerializableArgument_Registers()
	{
		GeneratorRun run = Run(Usings + "namespace App;\n" + Money + """
			[JsonSerializable(typeof(Optional<Money>))]
			public sealed partial class AppContext : JsonSerializerContext;
			""", compileOutput: false);

		Assert.Contains("Register<global::App.Money>();", run.Source(Registrations), StringComparison.Ordinal);
	}

	[Fact]
	public void ComplexTypeArguments_Compile()
	{
		GeneratorRun run = Run(Usings + "namespace App;\n" + Money + """
			public readonly record struct Point(int X);
			public sealed class Outer { public sealed class Inner { } }
			public sealed class Uses
			{
				public Optional<List<Money>> Many { get; set; }
				public Optional<Point?> Maybe { get; set; }
				public Optional<Outer.Inner> Nested { get; set; }
				public Optional<string> Text { get; set; }
			}
			""");

		Assert.Empty(run.Errors);
		string output = run.Source(Registrations);
		Assert.Contains("Register<global::System.Collections.Generic.List<global::App.Money>>();", output, StringComparison.Ordinal);
		Assert.Contains("Register<global::App.Point?>();", output, StringComparison.Ordinal);
		Assert.Contains("Register<global::App.Outer.Inner>();", output, StringComparison.Ordinal);
		Assert.Contains("Register<string>();", output, StringComparison.Ordinal);
	}

	[Fact]
	public void BuiltIns_Skipped() =>
		Assert.Empty(Run(Usings + "namespace App; public sealed class Uses { public Optional<int> A { get; set; } public Optional<Guid> B { get; set; } }").Sources);

	[Fact]
	public void OpenGeneric_Skipped()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;
			public static class Wrapper { public static Optional<T> Wrap<T>(T value) => Optional.Some(value); }
			public sealed class Box<T> { public Optional<T> Value { get; set; } public Optional<List<T>> Values { get; set; } }
			""");

		Assert.Empty(run.Sources);
		Assert.Empty(run.Diagnostics);
	}

	[Fact]
	public void UnboundAndErrorTypes_Skipped()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;
			public static class Uses
			{
				public static readonly Type Open = typeof(Optional<>);
			}
			""");

		Assert.Empty(run.Sources);
		Assert.Empty(run.Errors);
	}

	[Fact]
	public void NestedInGeneric_SkippedOrRegistered()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;
			public sealed class Box<T>
			{
				public sealed class Node { }
				public Optional<Node> Open { get; set; }
			}
			public sealed class Uses { public Optional<Box<int>.Node> Closed { get; set; } }
			""");

		Assert.Empty(run.Errors);
		string output = run.Source(Registrations);
		Assert.Contains("Register<global::App.Box<int>.Node>();", output, StringComparison.Ordinal);
		Assert.DoesNotContain("Box<T>", output, StringComparison.Ordinal);
	}

	[Fact]
	public void NestedInFileClass_Xoj001()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;
			file sealed class Outer
			{
				public sealed class Inner { }
				public Optional<Inner> Value { get; set; }
			}
			""");

		Assert.Empty(run.Errors);
		Assert.Contains(run.Diagnostics, diagnostic => diagnostic.Id == "XOJ001");
		Assert.Empty(run.Sources);
	}

	[Fact]
	public void WithoutTheRegistry_NothingEmitted()
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			"OldOptional",
			[CSharpSyntaxTree.ParseText("namespace System.Optionals { public readonly struct Optional<T> { } } namespace App { public sealed class Money { } public sealed class Uses { public System.Optionals.Optional<Money> A; } }")],
			[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
		GeneratorDriver driver = CSharpGeneratorDriver.Create(new OptionalJsonConverterGenerator()).RunGenerators(compilation);

		Assert.Empty(driver.GetRunResult().Results[0].GeneratedSources);
	}

	[Fact]
	public void NoOptionalType_NothingEmitted()
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			"NoOptional",
			[CSharpSyntaxTree.ParseText("namespace App { public sealed class Optional<T> { } public sealed class Uses { public Optional<string> A; } }")],
			[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
		GeneratorDriver driver = CSharpGeneratorDriver.Create(new OptionalJsonConverterGenerator()).RunGenerators(compilation);

		Assert.Empty(driver.GetRunResult().Results[0].GeneratedSources);
	}

	[Fact] // deferred minor NR5: nothing references the registration file, so the IDE need not build it
	public void ImplementationOutputsDisabled_ReportsDiagnosticsButEmitsNoRegistration()
	{
		CSharpCompilation compilation = Compile(Usings + "namespace App;\n" + Money + """
			public sealed class Holder
			{
				private sealed class Secret { }
				private Optional<Secret> _value;
				public Optional<Money> Amount { get; set; }
				public bool Has => !_value.IsEmpty;
			}
			""");

		GeneratorRunResult result = CSharpGeneratorDriver
			.Create(
				[new OptionalJsonConverterGenerator().AsSourceGenerator()],
				driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.Implementation))
			.RunGenerators(compilation)
			.GetRunResult().Results[0];

		Assert.Empty(result.GeneratedSources);
		Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "XOJ001");
	}

	[Fact]
	public void PrivateNested_Xoj001()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;
			public sealed class Holder
			{
				private sealed class Secret { }
				private Optional<Secret> _value;
				public bool Has => !_value.IsEmpty;
			}
			""");

		Diagnostic warning = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XOJ001");
		Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
		Assert.Contains("App.Holder.Secret", warning.GetMessage(), StringComparison.Ordinal);
		// A #pragma warning disable suppresses a generator warning only when its location is in a syntax tree of the compilation.
		Assert.NotNull(warning.Location.SourceTree);
		Assert.Empty(run.Sources);
	}

	[Fact]
	public void GeneratedCode_HasNoWarnings()
	{
		GeneratorRun run = Run(Usings + "namespace App;\n" + Money + """
			public sealed record Tag(string? Name);
			public sealed class Uses { public Optional<Money> A { get; set; } public Optional<Tag?> B { get; set; } }
			""");

		Assert.Empty(run.OutputDiagnostics.Where(diagnostic =>
			diagnostic.Severity >= DiagnosticSeverity.Warning
			&& diagnostic.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == true));
	}

	[Fact]
	public void UnchangedInput_IsCached()
	{
		CSharpCompilation compilation = Compile(Usings + "namespace App;\n" + Money + "public sealed class Uses { public Optional<Money> A { get; set; } }");
		GeneratorDriver driver = CSharpGeneratorDriver.Create(
			[new OptionalJsonConverterGenerator().AsSourceGenerator()],
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
		driver = driver.RunGenerators(compilation);

		CSharpCompilation edited = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("namespace Other; public sealed class Unrelated { }"));
		GeneratorRunResult result = driver.RunGenerators(edited).GetRunResult().Results[0];

		IncrementalGeneratorRunStep[] steps = [.. result.TrackedSteps["OptionalTypes"], .. result.TrackedOutputSteps.SelectMany(step => step.Value)];
		Assert.NotEmpty(steps);
		Assert.All(
			steps.SelectMany(step => step.Outputs),
			output => Assert.True(
				output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
				$"step output was {output.Reason}"));
	}

	[Fact] // an [Experimental] or warning-form [Obsolete] value type: the registration disables their ids
	public void ExperimentalOrObsoleteValue_RegistersWithoutWarnings()
	{
		GeneratorRun run = Run("#pragma warning disable XPX001, CS0618\n" + Usings + "namespace App;\n" + """
			[System.Diagnostics.CodeAnalysis.Experimental("XPX001")]
			public readonly record struct Trial(int Value);

			[System.Obsolete("old")]
			public readonly record struct Old(int Value);

			public sealed class Uses
			{
				public Optional<Trial> A { get; set; }
				public Optional<Old> B { get; set; }
			}
			""");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain(run.OutputDiagnostics, diagnostic => diagnostic.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == true);
		Assert.Contains("Register<global::App.Trial>();", run.Source(Registrations), StringComparison.Ordinal);
		Assert.Contains("Register<global::App.Old>();", run.Source(Registrations), StringComparison.Ordinal);
	}

	[Fact] // an error-form [Obsolete] value type cannot be referenced: XOJ001
	public void ErrorObsoleteValue_ReportsXOJ001()
	{
		GeneratorRun run = Run(Usings + "namespace App;\n" + """
			[System.Obsolete("gone", true)]
			public readonly record struct Gone(int Value);

			public sealed class Uses
			{
				public Optional<Gone> A { get; set; }
			}
			""", compileOutput: false);

		Assert.Contains(run.Diagnostics, diagnostic => diagnostic.Id == "XOJ001" && diagnostic.GetMessage().Contains("[Obsolete] as an error", StringComparison.Ordinal));
		Assert.DoesNotContain(run.Sources, source => source.SourceText.ToString().Contains("Gone", StringComparison.Ordinal));
	}

	private sealed record GeneratorRun(
		ImmutableArray<GeneratedSourceResult> Sources,
		ImmutableArray<Diagnostic> Diagnostics,
		ImmutableArray<Diagnostic> OutputDiagnostics)
	{
		public IEnumerable<Diagnostic> Errors => OutputDiagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

		public string Source(string hintName) => Sources.Single(source => source.HintName == hintName).SourceText.ToString();
	}

	/// <summary>Runs the generator and compiles its output (skipped when <paramref name="compileOutput"/> is false: a
	/// [JsonSerializable] context needs the System.Text.Json generator, which this driver does not run).</summary>
	private static GeneratorRun Run(string source, bool compileOutput = true)
	{
		CSharpCompilation compilation = Compile(source);
		GeneratorDriver driver = CSharpGeneratorDriver.Create(new OptionalJsonConverterGenerator())
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
		GeneratorRunResult result = driver.GetRunResult().Results[0];

		return new GeneratorRun(result.GeneratedSources, result.Diagnostics, compileOutput ? output.GetDiagnostics() : []);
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
			typeof(System.Optionals.Optional<>).Assembly.Location,
			typeof(System.Text.Json.JsonSerializer).Assembly.Location,
			System.IO.Path.Combine(runtimeDirectory, "System.Runtime.dll"),
			System.IO.Path.Combine(runtimeDirectory, "System.Collections.dll"),
			System.IO.Path.Combine(runtimeDirectory, "netstandard.dll"),
		}.Distinct(StringComparer.OrdinalIgnoreCase);

		return [.. paths.Select(path => MetadataReference.CreateFromFile(path))];
	}
}
