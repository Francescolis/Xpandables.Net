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
/// XDQ007: the pagination of a QueryPagedAsync sequence, asked before the enumeration, keeps the page's reader open for it;
/// a sequence whose pagination is read and that is never enumerated nor disposed holds the scope's connection. An EF Core
/// sequence holds nothing open: it is not reported.
/// </summary>
public sealed class PagedSequenceDisposalAnalyzerTests
{
	private const string Stubs = """
		namespace System.Collections.Generic
		{
			public readonly record struct Pagination(int? TotalCount);

			public interface IAsyncPagedEnumerable<out T> : IAsyncEnumerable<T>, System.IAsyncDisposable
			{
				System.Threading.Tasks.Task<Pagination> GetPaginationAsync(System.Threading.CancellationToken cancellationToken = default);
			}

			public static class Paged
			{
				public static System.Threading.Tasks.ValueTask<List<T>> ToListAsync<T>(this IAsyncPagedEnumerable<T> source) => default;
			}
		}

		namespace System.Data
		{
			public interface IDataRepository<TData>
			{
				System.Collections.Generic.IAsyncPagedEnumerable<TResult> QueryPagedAsync<TResult>(object query);
			}

			public class DataRepository<TData> : IDataRepository<TData>
			{
				public virtual System.Collections.Generic.IAsyncPagedEnumerable<TResult> QueryPagedAsync<TResult>(object query) => null!;
			}
		}

		namespace Microsoft.EntityFrameworkCore
		{
			public static class AsyncPagedQueryableExtensions
			{
				public static System.Collections.Generic.IAsyncPagedEnumerable<T> ToAsyncPagedEnumerable<T>(this System.Linq.IQueryable<T> source) => null!;
			}
		}
		""";

	[Fact]
	public async Task PaginationRead_WithoutDisposal_IsReported()
	{
		const string source = """
			using System.Collections.Generic;
			using System.Data;
			using System.Threading.Tasks;

			public static class App
			{
				public static async Task<int?> TotalAsync(IDataRepository<string> repository, object query)
				{
					var page = repository.QueryPagedAsync<string>(query);
					Pagination pagination = await page.GetPaginationAsync();
					return pagination.TotalCount;
				}
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));

		Assert.Equal("XDQ007", diagnostic.Id);
		Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
		Assert.Contains("'page'", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public async Task PaginationRead_OnTheCallItself_IsReported()
	{
		const string source = """
			using System.Data;
			using System.Threading.Tasks;

			public static class App
			{
				public static async Task<int?> TotalAsync(DataRepository<string> repository, object query) =>
					(await repository.QueryPagedAsync<string>(query).GetPaginationAsync()).TotalCount;
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));

		Assert.Contains("QueryPagedAsync", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact] // an EF Core sequence counts apart and reads its page into memory before a count: nothing stays open
	public async Task EntityFrameworkSequence_IsNotReported()
	{
		const string source = """
			using System.Linq;
			using System.Threading.Tasks;
			using Microsoft.EntityFrameworkCore;

			public static class App
			{
				public static async Task<int?> TotalAsync(IQueryable<string> orders)
				{
					var page = orders.ToAsyncPagedEnumerable();
					return (await page.GetPaginationAsync()).TotalCount;
				}
			}
			""";

		Assert.Empty(await DiagnosticsAsync(source));
	}

	[Theory]
	[InlineData("await using var page = repository.QueryPagedAsync<string>(query);\n_ = await page.GetPaginationAsync();")]
	[InlineData("var page = repository.QueryPagedAsync<string>(query);\n_ = await page.GetPaginationAsync();\nawait page.DisposeAsync();")]
	[InlineData("var page = repository.QueryPagedAsync<string>(query);\n_ = await page.GetPaginationAsync();\nawait foreach (string row in page) { }")]
	[InlineData("var page = repository.QueryPagedAsync<string>(query);\n_ = await page.GetPaginationAsync();\n_ = await page.ToListAsync();")]
	[InlineData("var page = repository.QueryPagedAsync<string>(query);\n_ = await page.GetPaginationAsync();\nKeep(page);")]
	[InlineData("var page = repository.QueryPagedAsync<string>(query);\nawait foreach (string row in page) { }")]
	[InlineData("await using (var page = repository.QueryPagedAsync<string>(query)) { _ = await page.GetPaginationAsync(); }")]
	public async Task ReleasedOrNotReadSequence_IsNotReported(string body)
	{
		string source = $$"""
			using System.Collections.Generic;
			using System.Data;
			using System.Threading.Tasks;

			public static class App
			{
				public static async Task RunAsync(IDataRepository<string> repository, object query)
				{
					{{body}}
				}

				private static void Keep(IAsyncPagedEnumerable<string> page) { }
			}
			""";

		Assert.Empty(await DiagnosticsAsync(source));
	}

	[Fact]
	public async Task ReturnedSequence_IsNotReported()
	{
		const string source = """
			using System.Collections.Generic;
			using System.Data;
			using System.Threading.Tasks;

			public static class App
			{
				public static async Task<IAsyncPagedEnumerable<string>> PageAsync(IDataRepository<string> repository, object query)
				{
					var page = repository.QueryPagedAsync<string>(query);
					_ = await page.GetPaginationAsync();
					return page;
				}
			}
			""";

		Assert.Empty(await DiagnosticsAsync(source));
	}

	[Fact]
	public async Task OtherPagedSequences_AreNotAnalyzed()
	{
		const string source = """
			using System.Collections.Generic;
			using System.Threading.Tasks;

			public static class App
			{
				public static async Task<int?> TotalAsync(IAsyncPagedEnumerable<string> page) => (await page.GetPaginationAsync()).TotalCount;
			}
			""";

		Assert.Empty(await DiagnosticsAsync(source));
	}

	[Fact]
	public async Task Fix_DeclaresTheSequenceWithAwaitUsing()
	{
		const string source = """
			using System.Collections.Generic;
			using System.Data;
			using System.Threading.Tasks;

			public static class App
			{
				public static async Task<int?> TotalAsync(IDataRepository<string> repository, object query)
				{
					// The page of the query.
					var page = repository.QueryPagedAsync<string>(query);
					return (await page.GetPaginationAsync()).TotalCount;
				}
			}
			""";

		string fixedSource = await FixAsync(source);

		Assert.Contains("\t\t// The page of the query.\n\t\tawait using var page = repository.QueryPagedAsync<string>(query);", fixedSource.ReplaceLineEndings("\n"), StringComparison.Ordinal);
		Assert.Empty(await DiagnosticsAsync(fixedSource));
	}

	[Fact]
	public async Task Fix_IsNotOffered_OutsideAnAsyncFunction()
	{
		const string source = """
			using System.Collections.Generic;
			using System.Data;
			using System.Threading.Tasks;

			public static class App
			{
				public static Task<Pagination> TotalAsync(IDataRepository<string> repository, object query)
				{
					var page = repository.QueryPagedAsync<string>(query);
					return page.GetPaginationAsync();
				}
			}
			""";

		Assert.Empty(await FixActionsAsync(source));
	}

	private static async Task<string> FixAsync(string source)
	{
		using var workspace = new AdhocWorkspace();
		Document document = CreateDocument(workspace, source);
		CodeAction action = Assert.Single(await RegisterAsync(document, source));
		Assert.Equal("Declare with 'await using'", action.Title);
		ApplyChangesOperation operation = Assert.IsType<ApplyChangesOperation>(Assert.Single(await action.GetOperationsAsync(CancellationToken.None)));
		return (await operation.ChangedSolution.GetDocument(document.Id)!.GetTextAsync()).ToString();
	}

	private static async Task<List<CodeAction>> FixActionsAsync(string source)
	{
		using var workspace = new AdhocWorkspace();
		return await RegisterAsync(CreateDocument(workspace, source), source);
	}

	private static async Task<List<CodeAction>> RegisterAsync(Document document, string source)
	{
		SyntaxTree tree = (await document.GetSyntaxTreeAsync())!;
		Diagnostic located = Assert.Single(
			(await DiagnosticsAsync(source)).Select(d => Diagnostic.Create(d.Descriptor, Location.Create(tree, d.Location.SourceSpan), d.GetMessage())));
		var fix = new PagedSequenceDisposalCodeFix();
		Assert.Contains("XDQ007", fix.FixableDiagnosticIds);
		var actions = new List<CodeAction>();
		await fix.RegisterCodeFixesAsync(new CodeFixContext(document, located, (action, _) => actions.Add(action), CancellationToken.None));
		return actions;
	}

	private static Document CreateDocument(AdhocWorkspace workspace, string source)
	{
		Project project = workspace.AddProject("App", LanguageNames.CSharp)
			.WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable))
			.AddMetadataReferences(References());
		project = project.AddDocument("Stubs.cs", SourceText.From(Stubs)).Project;
		return project.AddDocument("App.cs", SourceText.From(source));
	}

	private static async Task<ImmutableArray<Diagnostic>> DiagnosticsAsync(string source)
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			"test",
			[CSharpSyntaxTree.ParseText(source), CSharpSyntaxTree.ParseText(Stubs)],
			References(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

		Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

		return await compilation
			.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new PagedSequenceDisposalAnalyzer()))
			.GetAnalyzerDiagnosticsAsync();
	}

	private static MetadataReference[] References()
	{
		var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { typeof(object).Assembly.Location };
		foreach (string name in new[] { "netstandard", "System.Runtime", "System.Linq", "System.Linq.Expressions", "System.Collections" })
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
