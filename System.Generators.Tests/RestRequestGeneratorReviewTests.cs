using System.Rests;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace System.Generators.Tests;

/// <summary>The findings of the System.Rests R1 final review, each pinned by the source that exposed it.</summary>
public sealed partial class RestRequestGeneratorTests
{
	[Fact] // I1
	public void RequestNestedInAGenericType_RegistersTheUnboundDefinition()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			public class Api<T> where T : notnull
			{
				[RestGet("/x")]
				public sealed class Get : IRestRequest;

				[RestGet("/s")]
				public sealed class Stream : IRestRequestStream<T>;
			}
			""", "App");

		Assert.Empty(run.Errors);
		string output = run.Source(Registrations);
		Assert.Contains("typeof(global::App.Api<>.Get), static () =>", output, StringComparison.Ordinal);
		Assert.Contains("typeof(global::App.Api<>.Stream), static () =>", output, StringComparison.Ordinal);
		Assert.Single(run.Warnings, diagnostic => diagnostic.Id == "XRR003");
	}

	[Fact] // I2 (a): an internal attribute of the assembly declaring the base request
	public void InternalAttributeOfAnotherAssembly_Xrr001()
	{
		MetadataReference library = Run("""
			using System.Rests;
			namespace Lib;
			internal sealed class MyGetAttribute : RestAttribute;
			[MyGet]
			public abstract class LibBase : IRestRequest;
			""", "Lib").Reference;

		GeneratorRun run = Run("""
			namespace App;
			public sealed class FromLib : Lib.LibBase;
			""", "App", library);

		Assert.Empty(run.Errors);
		Assert.Single(run.Warnings, diagnostic => diagnostic.Id == "XRR001");
		Assert.Contains("typeof(global::App.FromLib), null", run.Source(Registrations), StringComparison.Ordinal);
	}

	[Fact] // I2 (b): a public attribute whose constructor is internal to its assembly
	public void AttributeWithAnInternalConstructorOfAnotherAssembly_Xrr001()
	{
		MetadataReference library = Run("""
			using System.Rests;
			namespace Lib;
			public sealed class OddAttribute : RestAttribute
			{
				internal OddAttribute() { }
			}
			public static class Holder
			{
				[Odd]
				public abstract class LibBase : IRestRequest;
			}
			""", "Lib").Reference;

		GeneratorRun run = Run("""
			namespace App;
			public sealed class FromLib : Lib.Holder.LibBase;
			""", "App", library);

		Assert.Empty(run.Errors);
		Assert.Single(run.Warnings, diagnostic => diagnostic.Id == "XRR001");
	}

	[Fact] // I2 (c)
	public void FileLocalRequest_Xrr002()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			[RestGet("/health")]
			file sealed class Health : IRestRequest;
			""", "App");

		Assert.Empty(run.Errors);
		Assert.Single(run.Warnings, diagnostic => diagnostic.Id == "XRR002");
	}

	[Fact] // I2 (d): an inaccessible stream element type
	public void PrivateStreamElement_Xrr003_TheAttributeStays()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			public static class Outer
			{
				private sealed record Row(int Id);

				[RestGet("/rows")]
				internal sealed class Rows : IRestRequestStream<Row>;
			}
			""", "App");

		Assert.Empty(run.Errors);
		Assert.Single(run.Warnings, diagnostic => diagnostic.Id == "XRR003");
		string output = run.Source(Registrations);
		Assert.Contains("typeof(global::App.Outer.Rows), static () =>", output, StringComparison.Ordinal);
		Assert.DoesNotContain("Row>", output, StringComparison.Ordinal);
	}

	[Fact] // M1, M2, M3: literals of every kind compile
	public void Literals_OfEveryKind_Compile()
	{
		GeneratorRun run = Run("""
			using System;
			using System.Rests;
			namespace App;
			[Flags] public enum Marks { None = 0, A = 1, B = 2, Minus = -8 }
			public sealed class RichAttribute : RestAttribute
			{
				public RichAttribute(string path, string? note = null) => Path = path;
				public float Weight { get; set; }
				public double Ratio { get; set; }
				public char Letter { get; set; }
				public long Big { get; set; }
				public Marks Marks { get; set; }
				public Type? Kind { get; set; }
				public string[]? Tags { get; set; }
				public int[]? Missing { get; set; }
				public string? @event { get; set; }
			}
			public static class Nest { public sealed class Inner<T>; }
			[Rich("a \"quoted\\ path\"", Weight = float.NaN, Ratio = 0.1, Letter = '\'', Big = -9000000000,
				Marks = Marks.A | Marks.Minus, Kind = typeof(Nest.Inner<int>), Tags = new[] { "x", null! }, Missing = null, @event = "e")]
			public sealed class Rich : IRestRequest;
			""", "App");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain(run.Warnings, diagnostic => diagnostic.Location.SourceTree?.FilePath.EndsWith(Registrations, StringComparison.Ordinal) == true);
		string output = run.Source(Registrations);
		Assert.Contains("global::System.Single.NaN", output, StringComparison.Ordinal);
		Assert.Contains("@event = ", output, StringComparison.Ordinal);
	}

	[Fact] // M4
	public void GenericStreamRequestWithAnInaccessibleAttribute_ReportsBoth()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			public static class Holder
			{
				private sealed class SecretAttribute : RestAttribute;

				[Secret]
				public sealed class Page<T> : IRestRequestStream<T> where T : notnull;
			}
			""", "App");

		Assert.Single(run.Warnings, diagnostic => diagnostic.Id == "XRR001");
		Assert.Single(run.Warnings, diagnostic => diagnostic.Id == "XRR003");
	}

	[Fact] // M5 (a)
	public void AttributeNotInherited_IsNotTakenFromTheBase()
	{
		GeneratorRun run = Run("""
			using System;
			using System.Rests;
			namespace App;
			[AttributeUsage(AttributeTargets.Class, Inherited = false)]
			public sealed class OwnAttribute : RestAttribute;
			[Own]
			public abstract class Base : IRestRequest;
			public sealed class Derived : Base;
			""", "App");

		Assert.Empty(run.Errors);
		Assert.Contains("typeof(global::App.Derived), null", run.Source(Registrations), StringComparison.Ordinal);
	}

	[Fact] // M5 (b): reflection threw AmbiguousMatchException
	public void TwoRestAttributes_Xrr004()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			[RestPost("/base")]
			public abstract class Base : IRestRequest;
			[RestGet("/derived")]
			public sealed class Derived : Base;
			""", "App");

		Assert.Single(run.Warnings, diagnostic => diagnostic.Id == "XRR004");
		Assert.Contains("typeof(global::App.Derived), null", run.Source(Registrations), StringComparison.Ordinal);
	}

	[Fact] // M6
	public void GenericRequestWithAClosedStream_KeepsItsDeserializer()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			public sealed record User(int Id);
			[RestGet("/search")]
			public sealed class Search<TFilter> : IRestRequestStream<User>;
			""", "App");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain(run.Warnings, diagnostic => diagnostic.Id == "XRR003");
		Assert.Contains("typeof(global::App.Search<>), static () => new global::System.Rests.RestGetAttribute(\"/search\"), typeof(global::App.User)", run.Source(Registrations), StringComparison.Ordinal);
	}

	[Fact] // M7 and M14: a partial whose base list is on its second declaration; the global namespace; a nested request
	public void PartialGlobalAndNestedRequests_AreRegistered()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			[RestGet("/global")]
			public sealed partial class GlobalRequest;
			public sealed partial class GlobalRequest : IRestRequest;
			namespace App
			{
				public static class Outer
				{
					[RestGet("/nested")]
					public sealed class Nested : IRestRequest;
				}
			}
			""", "App");

		Assert.Empty(run.Errors);
		string output = run.Source(Registrations);
		Assert.Contains("typeof(global::GlobalRequest), static () => new global::System.Rests.RestGetAttribute(\"/global\")", output, StringComparison.Ordinal);
		Assert.Contains("typeof(global::App.Outer.Nested)", output, StringComparison.Ordinal);
	}

	[Fact] // M14: an unrelated edit leaves the step cached
	public void UnrelatedEdit_IsCached()
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			"App",
			[CSharpSyntaxTree.ParseText("""
				using System.Rests;
				namespace App;
				[RestGet("/x")]
				public sealed class Get : IRestRequest;
				""")],
			GetReferences(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
		GeneratorDriver driver = CSharpGeneratorDriver.Create(
			[new RestRequestGenerator().AsSourceGenerator()],
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
		driver = driver.RunGenerators(compilation);

		CSharpCompilation edited = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("namespace Other; public sealed class Unrelated { }"));
		GeneratorRunResult result = driver.RunGenerators(edited).GetRunResult().Results[0];

		IncrementalGeneratorRunStep[] steps = [.. result.TrackedSteps["RestRequestTypes"], .. result.TrackedOutputSteps.SelectMany(step => step.Value)];
		Assert.NotEmpty(steps);
		Assert.All(
			steps.SelectMany(step => step.Outputs),
			output => Assert.True(
				output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
				$"step output was {output.Reason}"));
	}
}
