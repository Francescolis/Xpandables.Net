namespace System.Generators.Tests;

using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

public sealed class DataQueryArgsGeneratorTests
{
	/// <summary>
	/// The System.Data surface the generated code binds to, declared in source so the test does
	/// not depend on the Xpandables.Data assembly.
	/// </summary>
	private const string Stubs = """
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
				public static void Register<TArgs>(System.Func<TArgs> placeholder, string[] slotNames, bool[] nullableSlots) where TArgs : IDataQueryArgs { }
			}
		}
		""";

	[Fact]
	public void Positional_Record_Should_Get_Interface_ReadSlots_And_Constructor_Placeholder()
	{
		const string source = """
			using System.Data;

			namespace App;

			[DataQueryArgs]
			public sealed partial record ProductFilter(decimal MinPrice, int CategoryId, string NamePart, int PageIndex, int PageSize);
			""";

		string output = GetGeneratedOutput(source, "App.ProductFilter.DataQueryArgs.g.cs");

		Assert.Contains("partial record ProductFilter : global::System.Data.IDataQueryArgs", output);
		Assert.Contains("public object?[] ReadSlots() => new object?[] { MinPrice, CategoryId, NamePart, PageIndex, PageSize };", output);
		Assert.Contains("[global::System.Runtime.CompilerServices.ModuleInitializer]", output);
		Assert.Contains(
			"new global::App.ProductFilter(default(decimal)!, global::System.Data.DataQueryArgs.PagingMarker(1), default(string)!, global::System.Data.DataQueryArgs.PagingMarker(3), global::System.Data.DataQueryArgs.PagingMarker(4)),",
			output);
		Assert.Contains("new string[] { \"MinPrice\", \"CategoryId\", \"NamePart\", \"PageIndex\", \"PageSize\" }, new bool[] { false, false, false, false, false });", output);
		AssertCompiles(source);
	}

	[Fact]
	public void Settable_Int_Outside_Constructor_Should_Use_Object_Initializer()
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

		string output = GetGeneratedOutput(source, "App.Filter.DataQueryArgs.g.cs");

		Assert.Contains("new global::App.Filter() { Offset = global::System.Data.DataQueryArgs.PagingMarker(1), Limit = global::System.Data.DataQueryArgs.PagingMarker(2) }", output);
		AssertCompiles(source);
	}

	[Fact]
	public void Existing_ReadSlots_And_Interface_Should_Not_Be_Emitted_Twice()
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

		string output = GetGeneratedOutput(source, "App.Filter.DataQueryArgs.g.cs");

		Assert.DoesNotContain(": global::System.Data.IDataQueryArgs", output);
		Assert.DoesNotContain("public object?[] ReadSlots()", output);
		Assert.Contains("Register<global::App.Filter>", output);
		Assert.Contains("new string[] { \"Top\" }, new bool[] { false });", output);
		AssertCompiles(source);
	}

	[Fact]
	public void EmitsSlotNullability()
	{
		const string source = """
			#nullable enable
			using System.Data;

			namespace App;

			[DataQueryArgs]
			public sealed partial record Filter(string Name, string? Alias, int? Age, int Count, System.Collections.Generic.List<int>? Ids);
			""";

		string output = GetGeneratedOutput(source, "App.Filter.DataQueryArgs.g.cs");

		Assert.Contains("new string[] { \"Name\", \"Alias\", \"Age\", \"Count\", \"Ids\" }, new bool[] { false, true, true, false, true });", output);
		AssertCompiles(source);
	}

	[Fact]
	public void ObliviousReferenceSlot_IsNullable()
	{
		const string source = """
			#nullable disable
			using System.Data;

			namespace App;

			[DataQueryArgs]
			public sealed partial record Filter(string Name);
			""";

		string output = GetGeneratedOutput(source, "App.Filter.DataQueryArgs.g.cs");

		Assert.Contains("new bool[] { true });", output);
	}

	[Fact]
	public void Nested_Type_Should_Be_Emitted_Inside_Partial_Containers()
	{
		const string source = """
			using System.Data;

			namespace App;

			public static partial class Queries
			{
				[DataQueryArgs]
				public sealed partial record Filter(int Top);
			}
			""";

		string output = GetGeneratedOutput(source, "App.Queries.Filter.DataQueryArgs.g.cs");

		Assert.Contains("partial class Queries", output);
		Assert.Contains("partial record Filter : global::System.Data.IDataQueryArgs", output);
		AssertCompiles(source);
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

		List<Diagnostic> diagnostics = GetDiagnostics(source);

		Diagnostic diagnostic = Assert.Single(diagnostics, d => d.Id == "XDQ001");
		Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
		Assert.Contains("Filter", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public void Computed_Int_Property_Should_Report_XDQ003()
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

		List<Diagnostic> diagnostics = GetDiagnostics(source);

		Diagnostic diagnostic = Assert.Single(diagnostics, d => d.Id == "XDQ003");
		Assert.Contains("Filter.Offset", diagnostic.GetMessage(), StringComparison.Ordinal);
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

		List<Diagnostic> diagnostics = GetDiagnostics(source);

		Assert.Contains(diagnostics, d => d.Id == "XDQ002");
	}

	[Fact]
	public void UnchangedInput_IsCached()
	{
		const string source = """
			using System.Data;

			namespace App;

			[DataQueryArgs]
			public sealed partial record ProductFilter(decimal MinPrice, int PageIndex, int PageSize);
			""";

		(Compilation compilation, _) = CreateDriver(source);
		GeneratorDriver driver = CSharpGeneratorDriver.Create(
			[new DataQueryArgsGenerator().AsSourceGenerator()],
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
		driver = driver.RunGenerators(compilation);

		Compilation edited = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("namespace Other; public sealed class Unrelated { }"));
		GeneratorRunResult result = driver.RunGenerators(edited).GetRunResult().Results[0];

		IncrementalGeneratorRunStep[] steps = [.. result.TrackedSteps["DataQueryArgsTypes"], .. result.TrackedOutputSteps.SelectMany(step => step.Value)];
		Assert.NotEmpty(steps);
		Assert.All(
			steps.SelectMany(step => step.Outputs),
			output => Assert.True(
				output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
				$"step output was {output.Reason}"));
	}

	[Fact] // required members the constructor does not set are set in the placeholder: an int slot gets its marker
	public void RequiredMembers_AreSetInThePlaceholder()
	{
		const string source = """
			using System.Data;

			namespace App;

			public abstract class SearchBase
			{
				public required string Tenant { get; init; }
			}

			[DataQueryArgs]
			public sealed partial class Search : SearchBase
			{
				public required string Term { get; init; }
				public required int Take { get; init; }
				public string? Optional { get; set; }
				public required int Skipped;
			}
			""";

		AssertCompiles(source);
		string output = GetGeneratedOutput(source, "App.Search.DataQueryArgs.g.cs");
		Assert.Contains("Term = default!", output);
		Assert.Contains("Take = global::System.Data.DataQueryArgs.PagingMarker(1)", output);
		Assert.Contains("Tenant = default!", output);
		Assert.Contains("Skipped = default!", output);
		Assert.DoesNotContain("Optional = ", output);
	}

	[Fact] // a [SetsRequiredMembers] constructor sets them: no initializer
	public void RequiredMembers_SetByTheConstructor_AreNotSetAgain()
	{
		const string source = """
			using System.Data;
			using System.Diagnostics.CodeAnalysis;

			namespace App;

			[DataQueryArgs]
			public sealed partial class Search
			{
				[SetsRequiredMembers]
				public Search(string term) => Term = term;

				public required string Term { get; init; }
			}
			""";

		AssertCompiles(source);
		Assert.DoesNotContain("Term = default!", GetGeneratedOutput(source, "App.Search.DataQueryArgs.g.cs"));
	}

	[Fact] // a struct without a constructor: its required members are set in the initializer
	public void RequiredMembers_OfAStruct_AreSetInThePlaceholder()
	{
		const string source = """
			using System.Data;

			namespace App;

			[DataQueryArgs]
			public partial struct Page
			{
				public required int Size { get; init; }
				public required string Sort { get; init; }
			}
			""";

		AssertCompiles(source);
		Assert.Contains("Sort = default!", GetGeneratedOutput(source, "App.Page.DataQueryArgs.g.cs"));
	}

	[Fact] // a keyword type, container or namespace name is written escaped
	public void KeywordTypeAndNamespaceNames_AreEscaped()
	{
		const string source = """
			using System.Data;

			namespace App.@event;

			public static partial class @class
			{
				[DataQueryArgs]
				public sealed partial record @params(string Term);
			}
			""";

		AssertCompiles(source);
		string output = GetGeneratedOutput(source, "App.event.class.params.DataQueryArgs.g.cs");
		Assert.Contains("namespace App.@event", output);
		Assert.Contains("partial class @class", output);
		Assert.Contains("partial record @params", output);
	}

	[Fact] // a property whose name is a keyword is written as @name
	public void KeywordPropertyName_IsEscaped()
	{
		const string source = """
			using System.Data;

			namespace App;

			[DataQueryArgs]
			public sealed partial record Filter(string @class, int @int);
			""";

		AssertCompiles(source);
	}

	private static string GetGeneratedOutput(string source, string hintName)
	{
		(Compilation compilation, GeneratorDriver driver) = CreateDriver(source);
		GeneratorDriverRunResult result = driver.RunGenerators(compilation).GetRunResult();

		GeneratedSourceResult generated = result.Results
			.SelectMany(r => r.GeneratedSources)
			.Single(s => s.HintName == hintName);

		return generated.SourceText.ToString();
	}

	private static List<Diagnostic> GetDiagnostics(string source)
	{
		(Compilation compilation, GeneratorDriver driver) = CreateDriver(source);
		GeneratorDriverRunResult result = driver.RunGenerators(compilation).GetRunResult();
		return [.. result.Results.SelectMany(r => r.Diagnostics)];
	}

	private static void AssertCompiles(string source)
	{
		(Compilation compilation, GeneratorDriver driver) = CreateDriver(source);
		driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);

		List<Diagnostic> errors = [.. output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)];

		Assert.Empty(errors);
	}

	private static (Compilation Compilation, GeneratorDriver Driver) CreateDriver(string source)
	{
		var compilation = CSharpCompilation.Create(
			"test",
			[CSharpSyntaxTree.ParseText(Stubs), CSharpSyntaxTree.ParseText(source)],
			GetReferences(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

		return (compilation, CSharpGeneratorDriver.Create(new DataQueryArgsGenerator()));
	}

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
		foreach (string name in new[] { "netstandard", "System.Runtime", "System.ComponentModel", "System.ComponentModel.Primitives" })
		{
			try
			{
				Add(Assembly.Load(name).Location);
			}
			catch
			{
			}
		}

		return [.. refs];
	}
}
