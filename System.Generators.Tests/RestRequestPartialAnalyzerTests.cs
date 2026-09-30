using System.Collections.Immutable;
using System.Rests;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace System.Generators.Tests;

/// <summary>
/// XRR005: a request the RestRequestGenerator must complete is declared <c>partial</c>, as are the types containing it;
/// the "Make partial" code fix adds the modifier (System.Rests R1).
/// </summary>
public sealed class RestRequestPartialAnalyzerTests
{
	[Fact]
	public async Task AttributedRequestNotPartial_Xrr005()
	{
		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync("""
			using System.Rests;
			namespace App;
			[RestGet("/x")]
			public sealed class Plain : IRestRequest;
			"""));

		Assert.Equal("XRR005", diagnostic.Id);
		Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
		Assert.Contains("App.Plain", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public async Task StreamRequestNotPartial_Xrr005()
	{
		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync("""
			using System;
			using System.Rests;
			namespace App;
			public sealed record Row(int Id);
			public sealed class Rows : IRestRequestStream<Row>, IRestAttributeBuilder
			{
				public RestAttribute Build(IServiceProvider serviceProvider) => new RestGetAttribute("/rows");
			}
			"""));

		Assert.Equal("XRR005", diagnostic.Id);
	}

	[Fact]
	public async Task RequestNestedInANonPartialType_Xrr005()
	{
		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync("""
			using System.Rests;
			namespace App;
			public static class Outer
			{
				[RestGet("/x")]
				public sealed partial class Nested : IRestRequest;
			}
			"""));

		Assert.Equal("XRR005", diagnostic.Id);
		Assert.Contains("App.Outer", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Theory]
	[InlineData("""
		using System.Rests;
		namespace App;
		[RestGet("/x")]
		public sealed partial class Done : IRestRequest;
		""")]
	[InlineData("""
		using System.Rests;
		namespace App;
		[RestGet("/base")]
		public abstract partial class Base : IRestRequest;
		public sealed class Derived : Base;
		""")]
	[InlineData("""
		using System;
		using System.Rests;
		namespace App;
		public sealed class Built : IRestRequest, IRestAttributeBuilder
		{
			public RestAttribute Build(IServiceProvider serviceProvider) => new RestGetAttribute("/built");
		}
		""")]
	[InlineData("""
		using System.Rests;
		namespace App;
		[RestGet("/health")]
		file sealed class Health : IRestRequest;
		""")]
	[InlineData("""
		namespace App;
		public sealed class NotARequest;
		""")]
	public async Task NothingToGenerate_OrAlreadyPartial_NoXrr005(string source) =>
		Assert.Empty(await DiagnosticsAsync(source));

	[Fact]
	public async Task NoRestsReference_NothingIsAnalyzed()
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			"Plain",
			[CSharpSyntaxTree.ParseText("namespace App; public sealed class Plain;")],
			[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

		Assert.Empty(await compilation.WithAnalyzers([new RestRequestPartialAnalyzer()]).GetAnalyzerDiagnosticsAsync());
	}

	[Theory]
	[InlineData(
		"[RestGet(\"/x\")]\npublic sealed class Plain : IRestRequest;",
		"[RestGet(\"/x\")]\npublic sealed partial class Plain : IRestRequest;")]
	[InlineData(
		"[RestGet(\"/x\")]\nclass Bare : IRestRequest;",
		"[RestGet(\"/x\")]\npartial class Bare : IRestRequest;")]
	[InlineData(
		"[RestDelete(\"/x\")]\npublic readonly record struct Remove(int Id) : IRestRequest;",
		"[RestDelete(\"/x\")]\npublic readonly partial record struct Remove(int Id) : IRestRequest;")]
	[InlineData(
		"public static class Outer\n{\n\t[RestGet(\"/x\")]\n\tpublic sealed class Nested : IRestRequest;\n}",
		"public static partial class Outer\n{\n\t[RestGet(\"/x\")]\n\tpublic sealed partial class Nested : IRestRequest;\n}")]
	public async Task MakePartial_AddsTheModifierToTheRequestAndItsContainingTypes(string declaration, string expected)
	{
		const string header = "using System.Rests;\nnamespace App;\n";

		string fixedSource = await FixAsync(header + declaration);

		Assert.Equal(header + expected, fixedSource);
		Assert.Empty(await DiagnosticsAsync(fixedSource));
	}

	private static CSharpCompilation Compilation(string source) =>
		CSharpCompilation.Create(
			"App",
			[CSharpSyntaxTree.ParseText(source)],
			RestRequestGeneratorTests.GetReferences(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

	private static async Task<ImmutableArray<Diagnostic>> DiagnosticsAsync(string source)
	{
		CSharpCompilation compilation = Compilation(source);
		Assert.Empty(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));

		return await compilation.WithAnalyzers([new RestRequestPartialAnalyzer()]).GetAnalyzerDiagnosticsAsync();
	}

	private static async Task<string> FixAsync(string source)
	{
		using var workspace = new AdhocWorkspace();
		Project project = workspace.AddProject("App", LanguageNames.CSharp)
			.WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable))
			.AddMetadataReferences(RestRequestGeneratorTests.GetReferences());
		Document document = project.AddDocument("App.cs", SourceText.From(source));

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));
		var actions = new List<CodeAction>();
		var fix = new RestRequestPartialCodeFix();
		Assert.Contains(diagnostic.Id, fix.FixableDiagnosticIds);
		SyntaxTree tree = (await document.GetSyntaxTreeAsync())!;
		Diagnostic located = Diagnostic.Create(diagnostic.Descriptor, Location.Create(tree, diagnostic.Location.SourceSpan));
		await fix.RegisterCodeFixesAsync(new CodeFixContext(document, located, (action, _) => actions.Add(action), CancellationToken.None));

		CodeAction action = Assert.Single(actions);
		ApplyChangesOperation operation = Assert.IsType<ApplyChangesOperation>(Assert.Single(await action.GetOperationsAsync(CancellationToken.None)));
		Document changed = operation.ChangedSolution.GetDocument(document.Id)!;
		return (await changed.GetTextAsync()).ToString();
	}
}
