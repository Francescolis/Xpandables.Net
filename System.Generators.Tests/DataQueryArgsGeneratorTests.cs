namespace System.Generators.Tests;

using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;
using static VerifyXunit.Verifier;

/// <summary>
/// The [DataQueryArgs] generator, compiled against the real Xpandables.Data assembly: the generated code has to
/// bind to the actual <c>IDataQueryArgs&lt;TSelf&gt;</c> and <c>DataQueryArgs.Register&lt;TArgs&gt;()</c>.
/// </summary>
public sealed class DataQueryArgsGeneratorTests
{
	private static readonly MetadataReference[] _references = GeneratorHarness.References(typeof(DataQueryArgs).Assembly);

	[Fact]
	public Task Positional_Record_Should_Implement_The_Static_Contract()
	{
		const string source = """
			using System.Data;

			namespace App;

			[DataQueryArgs]
			public sealed partial record ProductFilter(decimal MinPrice, int CategoryId, string NamePart, int PageIndex, int PageSize);
			""";

		(GeneratorDriver driver, _) = GeneratorHarness.RunAndCompile(new DataQueryArgsGenerator(), Compile(source));
		string output = GeneratorHarness.Generated(driver, "App.ProductFilter.DataQueryArgs.g.cs");

		Assert.Contains("partial record ProductFilter : global::System.Data.IDataQueryArgs<global::App.ProductFilter>", output);
		Assert.Contains("public object?[] ReadSlots() => new object?[] { MinPrice, CategoryId, NamePart, PageIndex, PageSize };", output);
		Assert.Contains(
			"new global::App.ProductFilter(default!, global::System.Data.DataQueryArgs.PagingMarker(1), default!, global::System.Data.DataQueryArgs.PagingMarker(3), global::System.Data.DataQueryArgs.PagingMarker(4));",
			output);
		Assert.Contains("global::System.Data.DataQueryArgs.Register<global::App.ProductFilter>();", output);

		return Verify(driver).UseDirectory("Snapshots");
	}

	[Fact]
	public Task Settable_Int_Outside_Constructor_Should_Use_Object_Initializer()
	{
		const string source = """
			using System.Data;

			namespace App;

			[DataQueryArgs]
			public sealed partial class Filter
			{
				public bool OnlyActive { get; set; }
				public int Offset { get; set; }
				public int Limit { get; init; }
			}
			""";

		(GeneratorDriver driver, _) = GeneratorHarness.RunAndCompile(new DataQueryArgsGenerator(), Compile(source));
		string output = GeneratorHarness.Generated(driver, "App.Filter.DataQueryArgs.g.cs");

		Assert.Contains("new global::App.Filter() { Offset = global::System.Data.DataQueryArgs.PagingMarker(1), Limit = global::System.Data.DataQueryArgs.PagingMarker(2) }", output);

		return Verify(driver).UseDirectory("Snapshots");
	}

	[Fact]
	public void Existing_ReadSlots_And_Interface_Should_Not_Be_Emitted_Twice()
	{
		const string source = """
			using System.Data;

			namespace App;

			[DataQueryArgs]
			public sealed partial record Filter(int Top) : IDataQueryArgs<Filter>
			{
				public object?[] ReadSlots() => new object?[] { Top };
			}
			""";

		(GeneratorDriver driver, _) = GeneratorHarness.RunAndCompile(new DataQueryArgsGenerator(), Compile(source));
		string output = GeneratorHarness.Generated(driver, "App.Filter.DataQueryArgs.g.cs");

		Assert.DoesNotContain(": global::System.Data.IDataQueryArgs", output);
		Assert.DoesNotContain("public object?[] ReadSlots()", output);
		Assert.Contains("CreatePlaceholder()", output);
		Assert.Contains("Register<global::App.Filter>();", output);
	}

	[Fact]
	public void Type_Implementing_Only_The_Plain_Interface_Should_Get_The_Static_Contract()
	{
		const string source = """
			using System.Data;

			namespace App;

			[DataQueryArgs]
			public sealed partial record Filter(int Top) : IDataQueryArgs
			{
				public object?[] ReadSlots() => new object?[] { Top };
			}
			""";

		(GeneratorDriver driver, _) = GeneratorHarness.RunAndCompile(new DataQueryArgsGenerator(), Compile(source));
		string output = GeneratorHarness.Generated(driver, "App.Filter.DataQueryArgs.g.cs");

		Assert.Contains("partial record Filter : global::System.Data.IDataQueryArgs<global::App.Filter>", output);
		Assert.DoesNotContain("public object?[] ReadSlots()", output);
	}

	[Fact]
	public Task Nested_Type_Should_Be_Emitted_Inside_Partial_Containers()
	{
		const string source = """
			using System.Data;

			namespace App;

			public static partial class Queries
			{
				[DataQueryArgs]
				public readonly partial record struct Filter(int Top);
			}
			""";

		(GeneratorDriver driver, _) = GeneratorHarness.RunAndCompile(new DataQueryArgsGenerator(), Compile(source));
		string output = GeneratorHarness.Generated(driver, "App.Queries.Filter.DataQueryArgs.g.cs");

		Assert.Contains("partial class Queries", output);
		Assert.Contains("partial record struct Filter : global::System.Data.IDataQueryArgs<global::App.Queries.Filter>", output);

		return Verify(driver).UseDirectory("Snapshots");
	}

	[Fact]
	public void Global_Namespace_Type_Should_Compile()
	{
		const string source = """
			[System.Data.DataQueryArgs]
			public sealed partial record GlobalFilter(int Top);
			""";

		(GeneratorDriver driver, _) = GeneratorHarness.RunAndCompile(new DataQueryArgsGenerator(), Compile(source));

		Assert.Contains("partial record GlobalFilter", GeneratorHarness.Generated(driver, "GlobalFilter.DataQueryArgs.g.cs"));
	}

	[Fact]
	public void Types_With_The_Same_Name_In_Different_Scopes_Should_Get_Distinct_Files()
	{
		const string source = """
			using System.Data;

			namespace App
			{
				[DataQueryArgs]
				public sealed partial record Filter(int Top);

				public static partial class Queries
				{
					[DataQueryArgs]
					public sealed partial record Filter(int Top);
				}
			}

			namespace Other
			{
				[DataQueryArgs]
				public sealed partial record Filter(int Top);
			}
			""";

		(GeneratorDriver driver, _) = GeneratorHarness.RunAndCompile(new DataQueryArgsGenerator(), Compile(source));

		string[] hintNames = [.. driver.GetRunResult().Results.SelectMany(static r => r.GeneratedSources).Select(static s => s.HintName).Order(StringComparer.Ordinal)];
		Assert.Equal(["App.Filter.DataQueryArgs.g.cs", "App.Queries.Filter.DataQueryArgs.g.cs", "Other.Filter.DataQueryArgs.g.cs"], hintNames);
	}

	[Fact]
	public void Non_Partial_Type_Should_Report_XDQ001()
	{
		const string source = """
			using System.Data;

			namespace App;

			[DataQueryArgs]
			public sealed record Filter(int Top);
			""";

		List<Diagnostic> diagnostics = Run(source);

		Diagnostic diagnostic = Assert.Single(diagnostics, static d => d.Id == "XDQ001");
		Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
		Assert.Contains("Filter", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.Equal("Filter", SourceAt(source, diagnostic));
	}

	[Fact]
	public void Generic_Type_Should_Report_XDQ002()
	{
		const string source = """
			using System.Data;

			namespace App;

			[DataQueryArgs]
			public sealed partial record Filter<T>(T Value);
			""";

		Assert.Contains(Run(source), static d => d.Id == "XDQ002");
	}

	[Fact]
	public void Non_Partial_Container_Should_Report_XDQ002()
	{
		const string source = """
			using System.Data;

			namespace App;

			public static class Queries
			{
				[DataQueryArgs]
				public sealed partial record Filter(int Top);
			}
			""";

		Diagnostic diagnostic = Assert.Single(Run(source), static d => d.Id == "XDQ002");
		Assert.Contains("'Queries' is not partial", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public void Computed_Int_Property_Should_Report_XDQ003_At_The_Property()
	{
		const string source = """
			using System.Data;

			namespace App;

			[DataQueryArgs]
			public sealed partial record Filter(int PageIndex, int PageSize)
			{
				public int Offset => PageIndex * PageSize;
			}
			""";

		Diagnostic diagnostic = Assert.Single(Run(source), static d => d.Id == "XDQ003");
		Assert.Contains("Filter.Offset", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.Equal("Offset", SourceAt(source, diagnostic));
	}

	[Fact]
	public void More_Slots_Than_A_Compiled_Query_Supports_Should_Report_XDQ004()
	{
		string properties = string.Join(", ", Enumerable.Range(0, 65).Select(static i => $"int P{i}"));
		string source = $$"""
			using System.Data;

			namespace App;

			[DataQueryArgs]
			public sealed partial record Wide({{properties}});
			""";

		Diagnostic diagnostic = Assert.Single(Run(source), static d => d.Id == "XDQ004");
		Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
		Assert.Contains("'Wide' has 65 public properties", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.Contains("at most 64", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public void Exactly_The_Maximum_Number_Of_Slots_Should_Compile()
	{
		string properties = string.Join(", ", Enumerable.Range(0, 64).Select(static i => $"int P{i}"));
		string source = $$"""
			using System.Data;

			namespace App;

			[DataQueryArgs]
			public sealed partial record Wide({{properties}});
			""";

		(GeneratorDriver driver, _) = GeneratorHarness.RunAndCompile(new DataQueryArgsGenerator(), Compile(source));

		Assert.Empty(GeneratorHarness.Diagnostics(driver));
	}

	[Fact]
	public void An_Edit_Elsewhere_Should_Leave_Every_Step_Cached()
	{
		const string args = """
			using System.Data;

			namespace App;

			[DataQueryArgs]
			public sealed partial record Filter(int Top, string Name);
			""";

		CSharpCompilation first = Compile(args, "namespace App; public static class Other { }");
		CSharpCompilation second = first.ReplaceSyntaxTree(
			first.SyntaxTrees.Last(),
			CSharpSyntaxTree.ParseText("namespace App; public static class Other { public static int Value => 1; }", GeneratorHarness.ParseOptions));

		GeneratorHarness.AssertCached(
			new DataQueryArgsGenerator(),
			first,
			second,
			DataQueryArgsGenerator.TrackingNames.Analysis,
			DataQueryArgsGenerator.TrackingNames.Diagnostics,
			DataQueryArgsGenerator.TrackingNames.Model);
	}

	[Fact]
	public void An_Edit_That_Does_Not_Change_The_Type_Should_Not_Regenerate_It()
	{
		const string args = """
			using System.Data;

			namespace App;

			[DataQueryArgs]
			public sealed partial record Filter(int Top, string Name);
			""";

		CSharpCompilation first = Compile(args);

		// Same file, same type: the analysis re-runs on the edited tree, and must produce an equal model.
		CSharpCompilation second = first.ReplaceSyntaxTree(
			first.SyntaxTrees.Single(),
			CSharpSyntaxTree.ParseText(args + "\n// trailing comment\n", GeneratorHarness.ParseOptions));

		GeneratorHarness.AssertCached(
			new DataQueryArgsGenerator(),
			first,
			second,
			DataQueryArgsGenerator.TrackingNames.Diagnostics,
			DataQueryArgsGenerator.TrackingNames.Model);
	}

	[Fact]
	public void Against_A_System_Data_Without_The_Static_Contract_Should_Register_A_Placeholder_Factory()
	{
		// Xpandables.Generators ships in its own package; with a System.Data older than 10.1 the generic interface
		// does not exist, and the type is registered with a placeholder factory, as before.
		const string legacySurface = """
			namespace System.Data
			{
				[System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Struct)]
				public sealed class DataQueryArgsAttribute : System.Attribute { }

				public interface IDataQueryArgs
				{
					object?[] ReadSlots();
				}

				public static class DataQueryArgs
				{
					public static int PagingMarker(int index) => int.MinValue + index;
					public static void Register<TArgs>(System.Func<TArgs> placeholder, params string[] slotNames) where TArgs : IDataQueryArgs { }
				}
			}
			""";

		const string source = """
			using System.Data;

			namespace App;

			[DataQueryArgs]
			public sealed partial record Filter(string Name, int Top);
			""";

		CSharpCompilation compilation = GeneratorHarness.Compile(GeneratorHarness.FrameworkReferences(), legacySurface, source);
		(GeneratorDriver driver, _) = GeneratorHarness.RunAndCompile(new DataQueryArgsGenerator(), compilation);
		string output = GeneratorHarness.Generated(driver, "App.Filter.DataQueryArgs.g.cs");

		Assert.Contains("partial record Filter : global::System.Data.IDataQueryArgs", output);
		Assert.DoesNotContain("IDataQueryArgs<", output);
		Assert.Contains(
			"global::System.Data.DataQueryArgs.Register<global::App.Filter>(static () => new global::App.Filter(default!, global::System.Data.DataQueryArgs.PagingMarker(1)), \"Name\", \"Top\");",
			output);
	}

	private static CSharpCompilation Compile(params string[] sources) => GeneratorHarness.Compile(_references, sources);

	private static List<Diagnostic> Run(string source) =>
		GeneratorHarness.Diagnostics(GeneratorHarness.CreateDriver(new DataQueryArgsGenerator()).RunGenerators(Compile(source)));

	/// <summary>
	/// The text a diagnostic points at. A cached diagnostic is rebuilt from a path and spans, not from a syntax
	/// tree, so the span is read against the source it came from.
	/// </summary>
	private static string SourceAt(string source, Diagnostic diagnostic) =>
		source.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length);
}
