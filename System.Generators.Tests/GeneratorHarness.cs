namespace System.Generators.Tests;

using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

/// <summary>
/// Compiles sources against the real framework and Xpandables assemblies, runs a generator with step tracking,
/// and checks that its pipeline caches.
/// </summary>
internal static class GeneratorHarness
{
	public static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);

	// The shared framework only: the test process also trusts every assembly it depends on, Xpandables ones
	// included, and a test that declares its own surface must not see them.
	private static readonly Lazy<MetadataReference[]> _frameworkReferences = new(static () =>
	{
		string frameworkDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		return [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
			.Split(Path.PathSeparator)
			.Where(path => !string.IsNullOrEmpty(path)
				&& string.Equals(Path.GetDirectoryName(path), frameworkDirectory, StringComparison.OrdinalIgnoreCase))
			.Select(static path => MetadataReference.CreateFromFile(path))];
	});

	/// <summary>The shared framework assemblies.</summary>
	public static MetadataReference[] FrameworkReferences() => _frameworkReferences.Value;

	/// <summary>The shared framework assemblies, plus <paramref name="assemblies"/> and what they reference.</summary>
	public static MetadataReference[] References(params Assembly[] assemblies)
	{
		var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var references = new List<MetadataReference>();

		foreach (MetadataReference reference in _frameworkReferences.Value)
		{
			if (reference is PortableExecutableReference { FilePath: { } path } && paths.Add(Path.GetFileName(path)))
			{
				references.Add(reference);
			}
		}

		var pending = new Stack<Assembly>(assemblies);
		while (pending.Count > 0)
		{
			Assembly assembly = pending.Pop();
			if (!paths.Add(Path.GetFileName(assembly.Location)))
			{
				continue;
			}

			references.Add(MetadataReference.CreateFromFile(assembly.Location));
			foreach (AssemblyName dependency in assembly.GetReferencedAssemblies())
			{
				pending.Push(Assembly.Load(dependency));
			}
		}

		return [.. references];
	}

	/// <summary>Creates a library compilation of <paramref name="sources"/>.</summary>
	public static CSharpCompilation Compile(MetadataReference[] references, params string[] sources) =>
		CSharpCompilation.Create(
			"GeneratorTest",
			sources.Select(static source => CSharpSyntaxTree.ParseText(source, ParseOptions)),
			references,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

	/// <summary>A driver for <paramref name="generator"/> that tracks its incremental steps.</summary>
	public static GeneratorDriver CreateDriver(IIncrementalGenerator generator) =>
		CSharpGeneratorDriver.Create(
			[generator.AsSourceGenerator()],
			parseOptions: ParseOptions,
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

	/// <summary>Runs the generator and fails on any compilation error in the result.</summary>
	public static (GeneratorDriver Driver, Compilation Output) RunAndCompile(IIncrementalGenerator generator, Compilation compilation)
	{
		GeneratorDriver driver = CreateDriver(generator)
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out ImmutableArray<Diagnostic> generatorDiagnostics);

		Assert.Empty(generatorDiagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error));
		Assert.Empty(output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

		return (driver, output);
	}

	/// <summary>The source generated under <paramref name="hintName"/>.</summary>
	public static string Generated(GeneratorDriver driver, string hintName) =>
		driver.GetRunResult().Results
			.SelectMany(static r => r.GeneratedSources)
			.Single(s => s.HintName == hintName)
			.SourceText.ToString();

	/// <summary>The diagnostics the generator reported.</summary>
	public static List<Diagnostic> Diagnostics(GeneratorDriver driver) =>
		[.. driver.GetRunResult().Results.SelectMany(static r => r.Diagnostics)];

	/// <summary>
	/// Runs the generator on <paramref name="first"/>, then on <paramref name="second"/>, and checks that every
	/// output of <paramref name="trackingNames"/> in the second run was served from the cache (Cached or
	/// Unchanged), and that no step output holds a Roslyn object that would defeat caching.
	/// </summary>
	public static void AssertCached(IIncrementalGenerator generator, Compilation first, Compilation second, params string[] trackingNames)
	{
		GeneratorDriver driver = CreateDriver(generator).RunGenerators(first);
		GeneratorRunResult firstRun = driver.GetRunResult().Results.Single();

		foreach (string name in trackingNames)
		{
			Assert.True(firstRun.TrackedSteps.ContainsKey(name), $"Step '{name}' was not tracked.");
			foreach (IncrementalGeneratorRunStep step in firstRun.TrackedSteps[name])
			{
				foreach ((object value, IncrementalStepRunReason _) in step.Outputs)
				{
					AssertNoRoslynObjects(value, name, []);
				}
			}
		}

		GeneratorRunResult secondRun = driver.RunGenerators(second).GetRunResult().Results.Single();

		foreach (string name in trackingNames)
		{
			IncrementalStepRunReason[] reasons = [.. secondRun.TrackedSteps[name]
				.SelectMany(static step => step.Outputs)
				.Select(static output => output.Reason)];

			Assert.NotEmpty(reasons);
			Assert.All(reasons, reason => Assert.True(
				reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
				$"Step '{name}' produced a {reason} output; its model is not value-equatable."));
		}
	}

	private static void AssertNoRoslynObjects(object? value, string step, HashSet<object> visited)
	{
		if (value is null || value is string || value.GetType().IsPrimitive || value.GetType().IsEnum)
		{
			return;
		}

		Type type = value.GetType();
		Assert.False(
			value is ISymbol or Compilation or SyntaxNode or SyntaxTree or SemanticModel or Location,
			$"Step '{step}' holds a {type.Name}, which is never equal across runs.");

		if (!type.IsValueType && !visited.Add(value))
		{
			return;
		}

		if (value is IEnumerable sequence)
		{
			foreach (object? item in sequence)
			{
				AssertNoRoslynObjects(item, step, visited);
			}

			return;
		}

		// Only the generator's own models are walked; Roslyn value types such as TextSpan or DiagnosticDescriptor
		// are equatable in their own right.
		if (type.Assembly != typeof(System.Data.DataQueryArgsGenerator).Assembly)
		{
			return;
		}

		foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
		{
			AssertNoRoslynObjects(field.GetValue(value), step, visited);
		}
	}
}
