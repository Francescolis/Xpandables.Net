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
	public async Task DroppedAwaitedHelper_IsReported()
	{
		const string source = """
			using System.Data;
			using System.Threading.Tasks;

			public static class Filters
			{
				public static Task<DataQueryBuilder<string>> Helper(DataQueryBuilder<string> builder) => Task.FromResult(builder);
			}

			public static class App
			{
				public static async Task Run(DataQueryBuilder<string> query)
				{
					await Filters.Helper(query);
					await Filters.Helper(query).ConfigureAwait(false);
				}
			}
			""";

		ImmutableArray<Diagnostic> diagnostics = await DiagnosticsAsync(source);

		Assert.Equal(2, diagnostics.Length);
		Assert.All(diagnostics, d => Assert.Contains("Helper", d.GetMessage(), StringComparison.Ordinal));
		Assert.All(diagnostics, d => Assert.DoesNotContain("ConfigureAwait", d.GetMessage(), StringComparison.Ordinal));
	}

	[Fact]
	public async Task DroppedNonAwaitedTask_IsReported()
	{
		const string source = """
			using System.Data;
			using System.Threading.Tasks;

			public static class Filters
			{
				public static Task<DataQueryBuilder<string>> Helper(DataQueryBuilder<string> builder) => Task.FromResult(builder);
				public static ValueTask<DataQueryBuilder<string>> HelperValue(DataQueryBuilder<string> builder) => new(builder);
			}

			public static class App
			{
				public static void Run(DataQueryBuilder<string> query)
				{
					Filters.Helper(query);
					Filters.HelperValue(query);
				}
			}
			""";

		Assert.Equal(2, (await DiagnosticsAsync(source)).Length);
	}

	[Fact]
	public async Task DroppedAwaitedStoredTask_IsReported_OnTheAwaitExpression()
	{
		const string source = """
			using System.Data;
			using System.Threading.Tasks;

			public static class App
			{
				public static async Task Run(Task<DataQueryBuilder<string>> pending)
				{
					await pending;
				}
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));

		Assert.Contains("the awaited call", diagnostic.GetMessage(), StringComparison.Ordinal);
		int start = source.IndexOf("await pending", StringComparison.Ordinal);
		Assert.Equal(new TextSpan(start, "await pending".Length), diagnostic.Location.SourceSpan);
	}

	[Fact]
	public async Task DroppedConfiguredAwaitable_IsReported()
	{
		const string source = """
			using System.Data;
			using System.Threading.Tasks;

			public static class Filters
			{
				public static Task<DataQueryBuilder<string>> Helper(DataQueryBuilder<string> builder) => Task.FromResult(builder);
				public static ValueTask<DataQueryBuilder<string>> HelperValue(DataQueryBuilder<string> builder) => new(builder);
			}

			public static class App
			{
				public static void Run(DataQueryBuilder<string> query)
				{
					Filters.Helper(query).ConfigureAwait(false);
					Filters.HelperValue(query).ConfigureAwait(false);
				}
			}
			""";

		ImmutableArray<Diagnostic> diagnostics = await DiagnosticsAsync(source);

		Assert.Equal(2, diagnostics.Length);
		Assert.All(diagnostics, d => Assert.DoesNotContain("ConfigureAwait", d.GetMessage(), StringComparison.Ordinal));
	}

	[Fact]
	public async Task UsedAwaitedResults_AreNotReported()
	{
		const string source = """
			using System.Data;
			using System.Threading.Tasks;

			public static class Filters
			{
				public static Task<DataQueryBuilder<string>> Helper(DataQueryBuilder<string> builder) => Task.FromResult(builder);
			}

			public static class App
			{
				public static async Task Run(DataQueryBuilder<string> query)
				{
					query = await Filters.Helper(query);
					_ = await Filters.Helper(query);
					Task<DataQueryBuilder<string>> pending = Filters.Helper(query);
					query = await pending;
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

	[Fact]
	public async Task Fix_AssignsAnExpressionBodiedMember_AndAPublicSetterProperty()
	{
		const string source = """
			using System.Data;

			public sealed class App
			{
				private DataQueryBuilder<string> _query = null!;

				public void Run() => _query.Where(s => s.Length > 0);
			}
			""";

		Assert.Contains("=> _query = _query.Where(s => s.Length > 0);", await FixAsync(source), StringComparison.Ordinal);

		const string property = """
			using System.Data;

			public sealed class App
			{
				public DataQueryBuilder<string> Query { get; set; } = null!;

				public void Run()
				{
					Query.Where(s => s.Length > 0);
				}
			}
			""";

		Assert.Contains("Query = Query.Where(s => s.Length > 0);", await FixAsync(property), StringComparison.Ordinal);
	}

	[Fact]
	public async Task Fix_AssignsARefParameter_AndThisMember()
	{
		const string refParameter = """
			using System.Data;

			public static class App
			{
				public static void Run(ref DataQueryBuilder<string> query)
				{
					query.Take(2);
				}
			}
			""";

		Assert.Contains("query = query.Take(2);", await FixAsync(refParameter), StringComparison.Ordinal);

		const string thisMember = """
			using System.Data;

			public sealed class App
			{
				private DataQueryBuilder<string> _query = null!;

				public void Run()
				{
					this._query.Take(2);
				}
			}
			""";

		Assert.Contains("this._query = this._query.Take(2);", await FixAsync(thisMember), StringComparison.Ordinal);
	}

	[Fact]
	public async Task Fix_AssignsANestedConditionalAccess_OnANullableLocal()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object? Run(DataQueryBuilder<string>? start)
				{
					DataQueryBuilder<string>? query = start;
					query?.Where(s => s.Length > 0)?.Take(3);
					return query?.Build();
				}
			}
			""";

		Assert.Contains("query = query?.Where(s => s.Length > 0)?.Take(3);", await FixAsync(source), StringComparison.Ordinal);
	}

	[Fact]
	public async Task Fix_KeepsTheLeadingCommentAndIndentation()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Run(DataQueryBuilder<string> start)
				{
					DataQueryBuilder<string> query = start;
					// note
					query.Take(3);
					return query.Build();
				}
			}
			""";

		string fixedSource = await FixAsync(source);

		Assert.Contains("\t\t// note\n\t\tquery = query.Take(3);", fixedSource.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
	}

	[Fact]
	public async Task FixAll_AssignsEveryDroppedStatement()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Run(DataQueryBuilder<string> start)
				{
					DataQueryBuilder<string> query = start;
					query.Take(3);
					query.Where(s => s.Length > 0);
					return query.Build();
				}
			}
			""";

		using var workspace = new AdhocWorkspace();
		Document document = CreateDocument(workspace, source);
		ImmutableArray<Diagnostic> located = await LocatedAsync(document, source);
		Assert.Equal(2, located.Length);

		var fix = new DataQueryBuilderResultCodeFix();
		var context = new FixAllContext(
			document,
			fix,
			FixAllScope.Document,
			"Assign the result",
			["XDQ004"],
			new FixedDiagnostics(located),
			CancellationToken.None);
		CodeAction? action = await fix.GetFixAllProvider()!.GetFixAsync(context);
		Assert.NotNull(action);
		ApplyChangesOperation operation = Assert.IsType<ApplyChangesOperation>(Assert.Single(await action.GetOperationsAsync(CancellationToken.None)));
		string fixedSource = (await operation.ChangedSolution.GetDocument(document.Id)!.GetTextAsync()).ToString();

		Assert.Contains("query = query.Take(3);", fixedSource, StringComparison.Ordinal);
		Assert.Contains("query = query.Where(s => s.Length > 0);", fixedSource, StringComparison.Ordinal);
		AssertCompiles(fixedSource);
	}

	[Fact]
	public async Task Fix_IsNotOffered_ForReadOnlyFieldsForeachLocalsAndInitOnlyProperties()
	{
		const string readOnlyField = """
			using System.Data;

			public sealed class App
			{
				private readonly DataQueryBuilder<string> _query = null!;

				public void Run()
				{
					_query.Take(1);
				}
			}
			""";

		const string foreachLocal = """
			using System.Data;

			public static class App
			{
				public static void Run(DataQueryBuilder<string>[] queries)
				{
					foreach (DataQueryBuilder<string> query in queries)
					{
						query.Take(1);
					}
				}
			}
			""";

		const string initOnly = """
			using System.Data;

			public sealed class App
			{
				public DataQueryBuilder<string> Query { get; init; } = null!;

				public void Run()
				{
					Query.Take(1);
				}
			}
			""";

		Assert.Empty(await FixActionsAsync(readOnlyField));
		Assert.Empty(await FixActionsAsync(foreachLocal));
		Assert.Empty(await FixActionsAsync(initOnly));
	}

	[Fact]
	public async Task Fix_IsNotOffered_ForAPrivateSetterOfAnotherType()
	{
		const string source = """
			using System.Data;

			public sealed class Holder
			{
				public DataQueryBuilder<string> Query { get; private set; } = null!;
			}

			public static class App
			{
				public static void Run(Holder holder)
				{
					holder.Query.Take(1);
				}
			}
			""";

		Assert.Empty(await FixActionsAsync(source));
	}

	[Fact]
	public async Task Fix_IsNotOffered_ForAMemberOfAByValueStruct()
	{
		const string source = """
			using System.Data;

			public struct Box
			{
				public DataQueryBuilder<string> Query;
			}

			public static class App
			{
				public static void Run(Box box)
				{
					box.Query.Take(1);
				}
			}
			""";

		Assert.Empty(await FixActionsAsync(source));
	}

	[Fact]
	public async Task Fix_IsNotOffered_WhenAConditionalAccessWouldAssignToANonNullableTarget()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Run(DataQueryBuilder<string> start)
				{
					DataQueryBuilder<string> query = start;
					query?.Take(1);
					return query.Build();
				}
			}
			""";

		Assert.Empty(await FixActionsAsync(source));
	}

	[Fact]
	public async Task Fix_IsNotOffered_ForAProtectedSetterThroughABaseTypedReceiver()
	{
		const string source = """
			using System.Data;

			public class Base
			{
				public DataQueryBuilder<string> Query { get; protected set; } = null!;
			}

			public sealed class Derived : Base
			{
				public void Run(Base other)
				{
					other.Query.Take(1);
				}
			}
			""";

		Assert.Empty(await FixActionsAsync(source));
	}

	[Fact]
	public async Task Fix_IsNotOffered_ForAnImplicitThisMemberOfAStruct()
	{
		const string source = """
			using System.Data;

			public struct Box
			{
				public DataQueryBuilder<string> Query { get; set; }

				public readonly void Run()
				{
					Query.Take(1);
				}
			}
			""";

		Assert.Empty(await FixActionsAsync(source));
	}

	[Theory]
	[InlineData("this.Query.Take(1);", "this.Query = this.Query.Take(1);")]
	[InlineData("Query.Take(1);", "Query = Query.Take(1);")]
	public async Task Fix_AssignsAProtectedSetterProperty_ThroughThisAndImplicitThis(string dropped, string expected)
	{
		string source = $$"""
			using System.Data;

			public class App
			{
				public DataQueryBuilder<string> Query { get; protected set; } = null!;

				public void Run()
				{
					{{dropped}}
				}
			}
			""";

		Assert.Contains(expected, await FixAsync(source), StringComparison.Ordinal);
	}

	[Fact]
	public async Task Fix_IsNotOffered_ForAnAwaitedHelper()
	{
		const string source = """
			using System.Data;
			using System.Threading.Tasks;

			public static class Filters
			{
				public static Task<DataQueryBuilder<string>> Helper(DataQueryBuilder<string> builder) => Task.FromResult(builder);
			}

			public static class App
			{
				public static async Task Run()
				{
					DataQueryBuilder<string> query = null!;
					await Filters.Helper(query);
				}
			}
			""";

		Assert.Empty(await FixActionsAsync(source));
	}

	[Fact]
	public async Task Fix_IsNotOffered_ForADroppedCallInsideALambda()
	{
		// The property would become `_query = _query.With(...)`: the dropped call belongs to the lambda, not to the member body.
		const string source = """
			using System;
			using System.Data;

			public static class Ext
			{
				public static DataQueryBuilder<T> With<T>(this DataQueryBuilder<T> builder, Action<DataQueryBuilder<T>> configure) => builder;
			}

			public sealed class App
			{
				private DataQueryBuilder<string> _query = null!;

				public DataQueryBuilder<string> Filtered => _query.With(q => q.Where(x => x.Length > 0));
			}
			""";

		Assert.Empty(await FixActionsAsync(source));
	}

	[Fact]
	public async Task Fix_IsNotOffered_ForANullableReturningExtensionOnANonNullableTarget()
	{
		const string source = """
			using System.Data;

			public static class Ext
			{
				public static DataQueryBuilder<T>? MaybeFilter<T>(this DataQueryBuilder<T> builder) => builder;
			}

			public static class App
			{
				public static object Run(DataQueryBuilder<string> start)
				{
					DataQueryBuilder<string> query = start;
					query.MaybeFilter();
					return query.Build();
				}
			}
			""";

		Assert.Empty(await FixActionsAsync(source));
	}

	[Fact]
	public async Task Fix_IsNotOffered_ForATypeParameterReceiverThatMayBeAStruct()
	{
		const string source = """
			using System.Data;

			public interface IHolder
			{
				DataQueryBuilder<string> Query { get; set; }
			}

			public static class App
			{
				public static void M<T>(T h) where T : IHolder
				{
					h.Query.Take(1);
				}
			}
			""";

		Assert.Empty(await FixActionsAsync(source));
	}

	private sealed class FixedDiagnostics(ImmutableArray<Diagnostic> diagnostics) : FixAllContext.DiagnosticProvider
	{
		public override Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken) => Task.FromResult<IEnumerable<Diagnostic>>(diagnostics);

		public override Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken) => Task.FromResult<IEnumerable<Diagnostic>>(diagnostics);

		public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken) => Task.FromResult<IEnumerable<Diagnostic>>([]);
	}

	private static async Task<string> FixAsync(string source)
	{
		using var workspace = new AdhocWorkspace();
		Document document = CreateDocument(workspace, source);
		CodeAction action = Assert.Single(await RegisterAsync(document, source));
		Assert.Equal("Assign the result", action.Title);
		ApplyChangesOperation operation = Assert.IsType<ApplyChangesOperation>(Assert.Single(await action.GetOperationsAsync(CancellationToken.None)));
		string fixedSource = (await operation.ChangedSolution.GetDocument(document.Id)!.GetTextAsync()).ToString();
		AssertCompiles(fixedSource);
		return fixedSource;
	}

	private static async Task<List<CodeAction>> FixActionsAsync(string source)
	{
		using var workspace = new AdhocWorkspace();
		return await RegisterAsync(CreateDocument(workspace, source), source);
	}

	private static async Task<List<CodeAction>> RegisterAsync(Document document, string source)
	{
		ImmutableArray<Diagnostic> located = await LocatedAsync(document, source);
		var fix = new DataQueryBuilderResultCodeFix();
		Assert.Contains("XDQ004", fix.FixableDiagnosticIds);
		var actions = new List<CodeAction>();
		await fix.RegisterCodeFixesAsync(new CodeFixContext(document, Assert.Single(located), (action, _) => actions.Add(action), CancellationToken.None));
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

	private static async Task<ImmutableArray<Diagnostic>> LocatedAsync(Document document, string source)
	{
		SyntaxTree tree = (await document.GetSyntaxTreeAsync())!;
		return [.. (await DiagnosticsAsync(source)).Select(d => Diagnostic.Create(d.Descriptor, Location.Create(tree, d.Location.SourceSpan), d.GetMessage()))];
	}

	private static void AssertCompiles(string source)
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			"fixed",
			[CSharpSyntaxTree.ParseText(source), CSharpSyntaxTree.ParseText(Stubs)],
			References(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

		Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error || d.Id.StartsWith("CS86", StringComparison.Ordinal)));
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
