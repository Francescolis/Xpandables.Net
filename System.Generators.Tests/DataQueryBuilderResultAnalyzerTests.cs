namespace System.Generators.Tests;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Data;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

/// <summary>
/// XDQ004: <c>DataQueryBuilder&lt;T&gt;</c> is immutable, so a call whose result is dropped changes nothing — a filter
/// meant to apply silently does not.
/// </summary>
public sealed class DataQueryBuilderResultAnalyzerTests
{
	private const string Stubs = """
		namespace System.Data
		{
			public sealed class DataQueryBuilder<TData>
			{
				public DataQueryBuilder<TData> Where(System.Func<TData, bool> predicate) => this;
				public DataQueryBuilder<TData> Take(int count) => this;
				public object Build() => new object();
			}
		}
		""";

	[Fact]
	public async Task DroppedResult_IsReported()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Run(DataQueryBuilder<string> query, string? tenant)
				{
					if (tenant is not null)
					{
						query.Where(s => s == tenant);
					}

					return query.Build();
				}
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));

		Assert.Equal("XDQ004", diagnostic.Id);
		Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
		Assert.Contains("Where", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public async Task DroppedExtensionResult_IsReported()
	{
		const string source = """
			using System.Data;

			public static class Paging
			{
				public static DataQueryBuilder<T> Paged<T>(this DataQueryBuilder<T> builder, int page) => builder.Take(page);
			}

			public static class App
			{
				public static object Run(DataQueryBuilder<string> query)
				{
					query.Paged(2);
					return query.Build();
				}
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));

		Assert.Equal("XDQ004", diagnostic.Id);
		Assert.Contains("Paged", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public async Task DroppedStaticHelperResult_IsReported()
	{
		const string source = """
			using System.Data;

			public static class Filters
			{
				public static DataQueryBuilder<string> OwnedBy(DataQueryBuilder<string> builder, string owner) => builder.Where(s => s == owner);
			}

			public static class App
			{
				public static object Run(DataQueryBuilder<string> query)
				{
					Filters.OwnedBy(query, "me");
					return query.Build();
				}
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));

		Assert.Contains("OwnedBy", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public async Task DroppedConditionalAccessResult_IsReported()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object? Run(DataQueryBuilder<string>? query)
				{
					query?.Where(s => s.Length > 0);
					return query?.Build();
				}
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));

		Assert.Contains("Where", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public async Task DroppedNestedConditionalAccessResult_IsReported()
	{
		const string source = """
			using System.Data;

			public sealed class Holder
			{
				public DataQueryBuilder<string>? Query { get; set; }
			}

			public static class App
			{
				public static void Run(Holder? holder)
				{
					holder?.Query?.Where(s => s.Length > 0);
				}
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));

		Assert.Contains("Where", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public async Task UnrelatedVoidWhere_IsNotReported()
	{
		const string source = """
			using System.Data;

			public sealed class Other
			{
				public void Where(int x) { }
			}

			public static class App
			{
				public static void Run(Other other, DataQueryBuilder<string> query)
				{
					other.Where(1);
					_ = query.Build();
				}
			}
			""";

		Assert.Empty(await DiagnosticsAsync(source));
	}

	[Fact]
	public async Task UsedConditionalAccessResults_AreNotReported()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object? Run(DataQueryBuilder<string>? query)
				{
					var x = query?.Where(s => s.Length > 0);
					query = query?.Where(s => s.Length > 1)!;
					return x;
				}
			}
			""";

		Assert.Empty(await DiagnosticsAsync(source));
	}

	[Fact]
	public async Task DroppedChain_IsReportedOnce()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static void Run(DataQueryBuilder<string> query) => query.Where(s => s.Length > 0).Take(3);
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));

		Assert.Contains("Take", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public async Task UsedResults_AreNotReported()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Run(DataQueryBuilder<string> query)
				{
					query = query.Where(s => s.Length > 0);
					_ = query.Take(1);
					var other = query.Take(2);
					System.Func<DataQueryBuilder<string>> lazy = () => query.Take(3);
					return query.Where(s => s.Length > 1).Build();
				}
			}
			""";

		Assert.Empty(await DiagnosticsAsync(source));
	}

	[Fact]
	public async Task WithoutXpandablesData_NothingIsReported()
	{
		const string source = """
			public sealed class DataQueryBuilder<T>
			{
				public DataQueryBuilder<T> Where(System.Func<T, bool> predicate) => this;
			}

			public static class App
			{
				public static void Run(DataQueryBuilder<string> query) => query.Where(s => s.Length > 0);
			}
			""";

		Assert.Empty(await DiagnosticsAsync(source, withStubs: false));
	}

	[Fact]
	public async Task Fix_AssignsTheLocal()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Run(DataQueryBuilder<string> start, string tenant)
				{
					DataQueryBuilder<string> query = start;
					query.Where(s => s == tenant).Take(3);
					return query.Build();
				}
			}
			""";

		string fixedSource = await FixAsync(source);

		Assert.Contains("query = query.Where(s => s == tenant).Take(3);", fixedSource, StringComparison.Ordinal);
		Assert.Empty(await DiagnosticsAsync(fixedSource));
	}

	[Fact]
	public async Task Fix_AssignsTheField_ThroughAConditionalAccess()
	{
		const string source = """
			using System.Data;

			public sealed class App
			{
				private DataQueryBuilder<string>? _query;

				public object? Run()
				{
					_query?.Where(s => s.Length > 0);
					return _query?.Build();
				}
			}
			""";

		string fixedSource = await FixAsync(source);

		Assert.Contains("_query = _query?.Where(s => s.Length > 0);", fixedSource, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Fix_IsNotOffered_ForAByValueParameter()
	{
		// Assigning the parameter would compile and still lose the filter: the caller keeps its own builder.
		const string source = """
			using System.Data;

			public static class Paging
			{
				public static void Paged(this DataQueryBuilder<string> builder, int page)
				{
					builder.Take(page);
				}
			}
			""";

		Assert.Empty(await FixActionsAsync(source));
	}

	[Fact]
	public async Task Fix_IsNotOffered_WithoutAnAssignableReceiver()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static DataQueryBuilder<string> Start() => throw new System.NotSupportedException();

				public static void Run() => Start().Where(s => s.Length > 0);
			}
			""";

		Assert.Empty(await FixActionsAsync(source));
	}

	[Fact]
	public async Task Fix_IsNotOffered_ForANestedConditionalAccess()
	{
		const string source = """
			using System.Data;

			public sealed class Holder
			{
				public DataQueryBuilder<string>? Query { get; set; }
			}

			public static class App
			{
				public static void Run(Holder? holder) => holder?.Query?.Where(s => s.Length > 0);
			}
			""";

		Assert.Empty(await FixActionsAsync(source));
	}

	private static async Task<string> FixAsync(string source)
	{
		(Document document, List<CodeAction> actions) = await ActionsAsync(source);
		CodeAction action = Assert.Single(actions);
		Assert.Equal("Assign the result", action.Title);
		ApplyChangesOperation operation = Assert.IsType<ApplyChangesOperation>(Assert.Single(await action.GetOperationsAsync(CancellationToken.None)));
		return (await operation.ChangedSolution.GetDocument(document.Id)!.GetTextAsync()).ToString();
	}

	private static async Task<List<CodeAction>> FixActionsAsync(string source) => (await ActionsAsync(source)).Actions;

	private static async Task<(Document Document, List<CodeAction> Actions)> ActionsAsync(string source)
	{
		var workspace = new AdhocWorkspace();
		Project project = workspace.AddProject("App", LanguageNames.CSharp)
			.WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable))
			.AddMetadataReferences(References());
		project = project.AddDocument("Stubs.cs", SourceText.From(Stubs)).Project;
		Document document = project.AddDocument("App.cs", SourceText.From(source));

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));
		SyntaxTree tree = (await document.GetSyntaxTreeAsync())!;
		Diagnostic located = Diagnostic.Create(diagnostic.Descriptor, Location.Create(tree, diagnostic.Location.SourceSpan), diagnostic.GetMessage());

		var fix = new DataQueryBuilderResultCodeFix();
		Assert.Contains("XDQ004", fix.FixableDiagnosticIds);
		var actions = new List<CodeAction>();
		await fix.RegisterCodeFixesAsync(new CodeFixContext(document, located, (action, _) => actions.Add(action), CancellationToken.None));
		return (document, actions);
	}

	private static async Task<ImmutableArray<Diagnostic>> DiagnosticsAsync(string source, bool withStubs = true)
	{
		List<SyntaxTree> trees = [CSharpSyntaxTree.ParseText(source)];
		if (withStubs)
		{
			trees.Add(CSharpSyntaxTree.ParseText(Stubs));
		}

		CSharpCompilation compilation = CSharpCompilation.Create(
			"test",
			trees,
			References(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

		Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

		return await compilation
			.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new DataQueryBuilderResultAnalyzer()))
			.GetAnalyzerDiagnosticsAsync();
	}

	private static MetadataReference[] References()
	{
		var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { typeof(object).Assembly.Location };
		foreach (string name in new[] { "netstandard", "System.Runtime" })
		{
			try
			{
				paths.Add(Assembly.Load(name).Location);
			}
			catch
			{
			}
		}

		return [.. paths.Select(path => MetadataReference.CreateFromFile(path))];
	}
}
