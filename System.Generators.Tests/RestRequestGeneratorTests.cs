using System.Reflection;
using System.Rests;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;

namespace System.Generators.Tests;

/// <summary>The request metadata generator of Xpandables.Rests (System.Rests R1).</summary>
public sealed partial class RestRequestGeneratorTests
{
	private const string Registrations = "RestRequests.Registrations.g.cs";

	[Theory]
	[InlineData("RestGet", "RestGetAttribute")]
	[InlineData("RestPost", "RestPostAttribute")]
	[InlineData("RestPut", "RestPutAttribute")]
	[InlineData("RestDelete", "RestDeleteAttribute")]
	[InlineData("RestPatch", "RestPatchAttribute")]
	[InlineData("RestHead", "RestHeadAttribute")]
	[InlineData("RestOptions", "RestOptionsAttribute")]
	[InlineData("RestTrace", "RestTraceAttribute")]
	[InlineData("RestConnect", "RestConnectAttribute")]
	public void MethodAttribute_IsRebuilt(string attribute, string type)
	{
		GeneratorRun run = Run($$"""
			using System.Rests;
			namespace App;
			[{{attribute}}("/items/{id}", IsSecured = true, Location = RestSettings.Location.Query | RestSettings.Location.Path, Scheme = "Basic")]
			public sealed class Item : IRestRequest;
			""", "App");

		Assert.Empty(run.Errors);
		string output = run.Source(Registrations);
		Assert.Contains($"typeof(global::App.Item)", output, StringComparison.Ordinal);
		Assert.Contains($"new global::System.Rests.{type}(\"/items/{{id}}\")", output, StringComparison.Ordinal);
		Assert.Contains("IsSecured = true", output, StringComparison.Ordinal);
		Assert.Contains("Scheme = \"Basic\"", output, StringComparison.Ordinal);
		Assert.Contains("Location = (global::System.Rests.RestSettings.Location)", output, StringComparison.Ordinal);
	}

	[Fact]
	public void InheritedAttribute_IsRebuilt_AndTheAbstractBaseIsNotRegistered()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			[RestGet("/base")]
			public abstract class Base : IRestRequest;
			public sealed class Derived : Base;
			""", "App");

		Assert.Empty(run.Errors);
		string output = run.Source(Registrations);
		Assert.Contains("typeof(global::App.Derived), static () => new global::System.Rests.RestGetAttribute(\"/base\")", output, StringComparison.Ordinal);
		Assert.DoesNotContain("typeof(global::App.Base)", output, StringComparison.Ordinal);
	}

	[Fact] // Review Focus 1
	public void AttributeOnABaseInAReferencedAssembly_IsRebuilt()
	{
		MetadataReference library = Run("""
			using System.Rests;
			namespace Lib;
			[RestPost("/lib", IsSecured = true)]
			public abstract class LibBase : IRestRequest;
			""", "Lib").Reference;

		GeneratorRun run = Run("""
			namespace App;
			public sealed class FromLib : Lib.LibBase;
			""", "App", library);

		Assert.Empty(run.Errors);
		string output = run.Source(Registrations);
		Assert.Contains("typeof(global::App.FromLib), static () => new global::System.Rests.RestPostAttribute(\"/lib\") { IsSecured = true }", output, StringComparison.Ordinal);
	}

	[Fact]
	public void BuilderRequest_GetsNoAttribute()
	{
		GeneratorRun run = Run("""
			using System;
			using System.Rests;
			namespace App;
			[RestGet("/ignored")]
			public sealed class Built : IRestRequest, IRestAttributeBuilder
			{
				public RestAttribute Build(IServiceProvider serviceProvider) => new RestGetAttribute("/built");
			}
			""", "App");

		Assert.Empty(run.Errors);
		string output = run.Source(Registrations);
		Assert.Contains("typeof(global::App.Built), null", output, StringComparison.Ordinal);
		Assert.DoesNotContain("/ignored", output, StringComparison.Ordinal);
	}

	[Fact] // Review Focus 3
	public void BuilderStreamRequest_GetsItsDeserializerOnly()
	{
		GeneratorRun run = Run("""
			using System;
			using System.Rests;
			namespace App;
			public sealed record Row(int Id);
			public sealed class BuiltStream : IRestRequestStream<Row>, IRestAttributeBuilder
			{
				public RestAttribute Build(IServiceProvider serviceProvider) => new RestGetAttribute("/rows");
			}
			""", "App");

		Assert.Empty(run.Errors);
		string output = run.Source(Registrations);
		Assert.Contains("typeof(global::App.BuiltStream), null, typeof(global::App.Row)", output, StringComparison.Ordinal);
		Assert.Contains("new global::System.Rests.DefaultRestStreamDeserializer<global::App.Row>()", output, StringComparison.Ordinal);
	}

	[Fact]
	public void StreamAndPaged_GetClosedFactories()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			public sealed record Row(int Id);
			[RestGet("/rows")]
			public sealed class Rows : IRestRequestStream<Row>;
			[RestGet("/pages")]
			public sealed class Pages : IRestRequestStreamPaged<Row>
			{
				System.Type IRestRequestStreamPaged.ResultType => typeof(Row);
			}
			""", "App");

		Assert.Empty(run.Errors);
		string output = run.Source(Registrations);
		Assert.Contains("global::System.Rests.IRestStreamDeserializer<global::App.Row>", output, StringComparison.Ordinal);
		Assert.Contains("new global::System.Rests.DefaultRestStreamDeserializer<global::App.Row>()", output, StringComparison.Ordinal);
		Assert.Contains("pagedResultType: typeof(global::App.Row)", output, StringComparison.Ordinal);
		Assert.Contains("new global::System.Rests.DefaultRestStreamPagedDeserializer<global::App.Row>()", output, StringComparison.Ordinal);
	}

	[Fact]
	public void StructRequest_IsRegistered()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			[RestDelete("/items")]
			public readonly record struct Remove(int Id) : IRestRequest;
			""", "App");

		Assert.Empty(run.Errors);
		Assert.Contains("typeof(global::App.Remove)", run.Source(Registrations), StringComparison.Ordinal);
	}

	[Fact]
	public void GenericRequest_RegistersItsDefinition()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			[RestGet("/page")]
			public sealed class Page<T> : IRestRequest;
			""", "App");

		Assert.Empty(run.Errors);
		Assert.Contains("typeof(global::App.Page<>), static () => new global::System.Rests.RestGetAttribute(\"/page\")", run.Source(Registrations), StringComparison.Ordinal);
	}

	[Fact]
	public void GenericStreamRequest_Xrr003()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			[RestGet("/page")]
			public sealed class Page<T> : IRestRequestStream<T> where T : notnull;
			""", "App");

		Diagnostic warning = Assert.Single(run.Warnings, diagnostic => diagnostic.Id == "XRR003");
		Assert.Contains("App.Page<T>", warning.GetMessage(), StringComparison.Ordinal);
		string output = run.Source(Registrations);
		Assert.Contains("typeof(global::App.Page<>), static () =>", output, StringComparison.Ordinal);
		Assert.DoesNotContain("DefaultRestStreamDeserializer", output, StringComparison.Ordinal);
	}

	[Fact]
	public void InaccessibleRequest_Xrr002()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			public static class Holder
			{
				[RestGet("/hidden")]
				private sealed class Hidden : IRestRequest;
			}
			""", "App");

		Assert.Single(run.Warnings, diagnostic => diagnostic.Id == "XRR002");
		Assert.DoesNotContain(run.Result.Results[0].GeneratedSources, source => source.SourceText.ToString().Contains("Hidden", StringComparison.Ordinal));
	}

	[Fact]
	public void InaccessibleAttribute_Xrr001()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			public static class Holder
			{
				private sealed class SecretAttribute : RestAttribute;

				[Secret]
				public sealed class Uses : IRestRequest;
			}
			""", "App");

		Assert.Single(run.Warnings, diagnostic => diagnostic.Id == "XRR001");
		Assert.Contains("typeof(global::App.Holder.Uses), null", run.Source(Registrations), StringComparison.Ordinal);
	}

	[Fact]
	public void NoRestsReference_GeneratesNothing()
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			"Plain",
			[CSharpSyntaxTree.ParseText("namespace App; public sealed class Plain;")],
			[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

		GeneratorRunResult result = CSharpGeneratorDriver.Create(new RestRequestGenerator())
			.RunGenerators(compilation).GetRunResult().Results[0];

		Assert.Empty(result.GeneratedSources);
	}

	private sealed record GeneratorRun(Compilation Compilation, GeneratorDriverRunResult Result)
	{
		public string Source(string hintName) =>
			Result.Results[0].GeneratedSources.Single(source => source.HintName == hintName).SourceText.ToString();

		public IReadOnlyList<Diagnostic> Diagnostics =>
			[.. Result.Diagnostics, .. Compilation.GetDiagnostics()];

		public IReadOnlyList<Diagnostic> Errors =>
			[.. Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)];

		public IReadOnlyList<Diagnostic> Warnings =>
			[.. Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning)];

		public MetadataReference Reference => Compilation.ToMetadataReference();
	}

	private static GeneratorRun Run(string source, string assemblyName, params MetadataReference[] references)
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			assemblyName,
			[CSharpSyntaxTree.ParseText(source)],
			[.. GetReferences(), .. references],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
		GeneratorDriver driver = CSharpGeneratorDriver.Create(new RestRequestGenerator())
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
		return new GeneratorRun(output, driver.GetRunResult());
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
		Add(typeof(IServiceCollection).Assembly.Location);
		Add(typeof(ServiceCollection).Assembly.Location);
		Add(typeof(IRestRequest).Assembly.Location);

		foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
		{
			if (!assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
			{
				Add(assembly.Location);
			}
		}

		foreach (string name in new[] { "netstandard", "System.Runtime", "System.ComponentModel", "System.Net.Http" })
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
