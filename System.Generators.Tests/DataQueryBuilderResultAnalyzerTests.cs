namespace System.Generators.Tests;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Data;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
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
