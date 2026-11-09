namespace System.Generators.Tests;

using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

public sealed class CompiledQueryOverloadGeneratorTests
{
	private const string Marker = """
		namespace System.Data
		{
			[System.AttributeUsage(System.AttributeTargets.Class)]
			internal sealed class GenerateCompiledQueryOverloadsAttribute : System.Attribute { }
		}

		""";

	[Fact] // a keyword-named class or namespace, and CRLF output
	public void KeywordNamedClass_Compiles_WithCrlfLineEndings()
	{
		(string output, IReadOnlyList<Diagnostic> errors) = Run(Marker + """
			namespace App.@event
			{
				[System.Data.GenerateCompiledQueryOverloads]
				public static partial class @class { }
			}
			""");

		Assert.Empty(errors);
		Assert.Contains("namespace App.@event;", output);
		Assert.Contains("public static partial class @class", output);
		Assert.DoesNotMatch(@"(?<!\r)\n", output);
	}

	[Fact] // the step is tracked, so its caching is checked
	public void UnrelatedEdit_KeepsTheTargetCached()
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			"App",
			[CSharpSyntaxTree.ParseText(Marker + """
				namespace App
				{
					[System.Data.GenerateCompiledQueryOverloads]
					public static partial class Extensions { }
				}
				""")],
			[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
		GeneratorDriver driver = CSharpGeneratorDriver.Create(
			[new CompiledQueryOverloadGenerator().AsSourceGenerator()],
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
		driver = driver.RunGenerators(compilation);

		GeneratorRunResult result = driver
			.RunGenerators(compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("namespace Other { public sealed class Unrelated { } }")))
			.GetRunResult().Results[0];

		IncrementalGeneratorRunStep[] steps = [.. result.TrackedSteps["CompiledQueryTargets"], .. result.TrackedOutputSteps.SelectMany(step => step.Value)];
		Assert.NotEmpty(steps);
		Assert.All(
			steps.SelectMany(step => step.Outputs),
			output => Assert.True(
				output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
				$"step output was {output.Reason}"));
	}

	[Fact]
	public void Marker_EmitsThe36Overloads()
	{
		(string output, IReadOnlyList<Diagnostic> errors) = Run(Marker + """
			namespace App
			{
				[System.Data.GenerateCompiledQueryOverloads]
				public static partial class Extensions { }
			}
			""");

		Assert.Empty(errors);
		Assert.Contains("public static partial class Extensions", output);
		Assert.Equal(36, Regex.Matches(output, @"^\s*public static (?!partial)", RegexOptions.Multiline).Count);
		Assert.Contains("""
				public static global::System.Collections.Generic.IAsyncEnumerable<TResult> QueryAsync<TData, TArg1, TArg2, TArg3, TResult>(
					this global::System.Data.IDataRepository<TData> repository,
					global::System.Data.CompiledDataQuery<TData, TArg1, TArg2, TArg3, TResult> query,
					TArg1 arg1,
					TArg2 arg2,
					TArg3 arg3,
					global::System.Threading.CancellationToken cancellationToken = default)
					where TData : class
			""".Replace("\r\n", "\n", StringComparison.Ordinal), output.Replace("\r\n", "\n", StringComparison.Ordinal));
		Assert.Contains("return repository.CountAsync(query.Bind(arg), cancellationToken);", output);
		Assert.Contains("/// <param name=\"arg8\">The value bound to the query's eighth argument slot.</param>", output);
	}

	private const string UpdateMarker = """
		namespace System.Data
		{
			[System.AttributeUsage(System.AttributeTargets.Class)]
			internal sealed class GenerateCompiledUpdateOverloadsAttribute : System.Attribute { }
		}

		""";

	[Fact] // UpdateAsync for every CompiledDataUpdate arity, 0 to 8, binding the arguments in order
	public void UpdateMarker_EmitsTheNineUpdateOverloads()
	{
		(string output, IReadOnlyList<Diagnostic> errors) = Run(UpdateMarker + """
			namespace App
			{
				[System.Data.GenerateCompiledUpdateOverloads]
				public static partial class Updates { }
			}
			""");

		Assert.Empty(errors);
		Assert.Contains("public static partial class Updates", output);
		Assert.Equal(9, Regex.Matches(output, @"^\s*public static global::System.Threading.Tasks.Task<int> UpdateAsync<", RegexOptions.Multiline).Count);
		Assert.Contains("""
				public static global::System.Threading.Tasks.Task<int> UpdateAsync<TData, TArg1, TArg2>(
					this global::System.Data.IDataRepository<TData> repository,
					global::System.Data.CompiledDataUpdate<TData, TArg1, TArg2> update,
					TArg1 arg1,
					TArg2 arg2,
					global::System.Threading.CancellationToken cancellationToken = default)
					where TData : class
			""".Replace("\r\n", "\n", StringComparison.Ordinal), output.Replace("\r\n", "\n", StringComparison.Ordinal));
		Assert.Contains("return repository.UpdateAsync(update.Bind(), cancellationToken);", output);
		Assert.Contains("return repository.UpdateAsync(update.Bind(arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8), cancellationToken);", output);
		Assert.Contains("/// <param name=\"arg\">The value bound to the update's argument slot.</param>", output);
		Assert.DoesNotMatch(@"(?<!\r)\n", output);
	}

	[Fact] // each marker gets its own overloads, nothing of the other
	public void BothMarkers_EachGetsItsOwnOverloads()
	{
		(string output, IReadOnlyList<Diagnostic> errors) = Run(Marker + UpdateMarker + """
			namespace App
			{
				[System.Data.GenerateCompiledQueryOverloads]
				public static partial class Queries { }

				[System.Data.GenerateCompiledUpdateOverloads]
				public static partial class Updates { }
			}
			""");

		Assert.Empty(errors);
		Assert.Equal(45, Regex.Matches(output, @"^\s*public static (?!partial)", RegexOptions.Multiline).Count);
	}

	[Fact] // the update step is tracked, so its caching is checked
	public void UnrelatedEdit_KeepsTheUpdateTargetCached()
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			"App",
			[CSharpSyntaxTree.ParseText(UpdateMarker + """
				namespace App
				{
					[System.Data.GenerateCompiledUpdateOverloads]
					public static partial class Updates { }
				}
				""")],
			[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
		GeneratorDriver driver = CSharpGeneratorDriver.Create(
			[new CompiledQueryOverloadGenerator().AsSourceGenerator()],
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
		driver = driver.RunGenerators(compilation);

		GeneratorRunResult result = driver
			.RunGenerators(compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("namespace Other { public sealed class Unrelated { } }")))
			.GetRunResult().Results[0];

		IncrementalGeneratorRunStep[] steps = [.. result.TrackedSteps["CompiledUpdateTargets"], .. result.TrackedOutputSteps.SelectMany(step => step.Value)];
		Assert.NotEmpty(steps);
		Assert.All(
			steps.SelectMany(step => step.Outputs),
			output => Assert.True(
				output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
				$"step output was {output.Reason}"));
	}

	[Fact]
	public void ConsumerWithoutMarker_GetsNoOverloads()
	{
		(string output, _) = Run("namespace App { public static partial class Extensions { } }");

		Assert.Empty(output);
	}

	private static (string Output, IReadOnlyList<Diagnostic> Errors) Run(string source)
	{
		string runtimeDirectory = System.IO.Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		MetadataReference[] references = [.. new[]
		{
			typeof(object).Assembly.Location,
			typeof(DataRecordMetadata).Assembly.Location,
			typeof(DbDataReader).Assembly.Location,
			typeof(IAsyncEnumerable<>).Assembly.Location,
			System.IO.Path.Combine(runtimeDirectory, "System.Runtime.dll"),
			System.IO.Path.Combine(runtimeDirectory, "System.Collections.dll"),
			System.IO.Path.Combine(runtimeDirectory, "System.Threading.Tasks.dll"),
			System.IO.Path.Combine(runtimeDirectory, "netstandard.dll"),
		}.Distinct(StringComparer.OrdinalIgnoreCase).Select(path => MetadataReference.CreateFromFile(path))];

		var compilation = CSharpCompilation.Create(
			"App",
			[CSharpSyntaxTree.ParseText(source)],
			references,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
		CSharpGeneratorDriver.Create(new CompiledQueryOverloadGenerator())
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updated, out _);

		string output = string.Concat(updated.SyntaxTrees.Skip(1).Select(tree => tree.ToString()));
		return (output, [.. updated.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)]);
	}
}
