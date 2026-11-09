namespace System.Generators.Tests;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Data;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

/// <summary>
/// XDQ005: inside <c>DataUpdater.Compile</c>, the constant overload of <c>SetProperty</c> reads the argument placeholder
/// once, when the factory runs, so the compiled update would write that placeholder on every execution.
/// </summary>
public sealed class DataUpdaterCompileAnalyzerTests
{
	private const string Stubs = """
		namespace System.Data
		{
			using System;
			using System.Linq.Expressions;

			public sealed class DataQueryArgs<T> { public T Value => default!; }
			public sealed class Filter<TData> { }
			public sealed class DataUpdater<TData>
			{
				public DataUpdater<TData> SetProperty<TProperty>(Expression<Func<TData, TProperty>> property, Expression<Func<TData, TProperty>> value) => this;
				public DataUpdater<TData> SetProperty<TProperty>(Expression<Func<TData, TProperty>> property, TProperty value) => this;
			}

			public abstract class DataUpdater
			{
				public static DataUpdater<TData> For<TData>() => new();
				public static DataUpdater<TData> SetProperty<TData, TProperty>(Expression<Func<TData, TProperty>> property, Expression<Func<TData, TProperty>> value) => new();
				public static DataUpdater<TData> SetProperty<TData, TProperty>(Expression<Func<TData, TProperty>> property, TProperty value) => new();
				public static object Compile<TData, TArg>(Func<DataQueryArgs<TArg>, (Filter<TData> Query, DataUpdater<TData> Updater)> factory) => factory;
				public static object Compile<TData>(Func<(Filter<TData> Query, DataUpdater<TData> Updater)> factory) => factory;
				public static object Compile<TData, TArgs>(Func<TArgs, (Filter<TData> Query, DataUpdater<TData> Updater)> factory, int custom = 0)
					where TArgs : IDataQueryArgs => factory;
			}

			public interface IDataQueryArgs { }
		}

		public sealed record RenameArgs(string Name) : System.Data.IDataQueryArgs;

		public sealed class Product { public string Name { get; set; } = ""; public decimal Price { get; set; } }
		""";

	[Fact]
	public async Task ConstantReadingTheSlot_IsReported()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Rename = DataUpdater.Compile<Product, string>(args => (
					new Filter<Product>(),
					DataUpdater.For<Product>().SetProperty(p => p.Name, args.Value)));
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));

		Assert.Equal("XDQ005", diagnostic.Id);
		Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
		Assert.Contains("args.Value", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact] // a slot inside a larger constant expression is read now too
	public async Task ConstantComputedFromTheSlot_IsReported()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Reprice = DataUpdater.Compile<Product, decimal>(args => (
					new Filter<Product>(),
					DataUpdater.For<Product>().SetProperty(p => p.Price, args.Value * 2)));
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));
		Assert.Equal("XDQ005", diagnostic.Id);
		Assert.Contains("'args.Value * 2'", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact] // a local assigned from the slot, then from that local, holds the placeholder too
	public async Task ConstantFromALocalHoldingTheSlot_IsReported()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Rename = DataUpdater.Compile<Product, string>(args =>
				{
					string name = args.Value;
					string upper = name.ToUpperInvariant();
					return (new Filter<Product>(), DataUpdater.For<Product>().SetProperty(p => p.Name, upper));
				});
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));
		Assert.Equal("XDQ005", diagnostic.Id);
		Assert.Contains("'args.Value'", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact] // the argument of a [DataQueryArgs] type of your own is a placeholder too
	public async Task ConstantReadingACustomArgumentType_IsReported()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Rename = DataUpdater.Compile<Product, RenameArgs>(args => (
					new Filter<Product>(),
					DataUpdater.For<Product>().SetProperty(p => p.Name, args.Name)));
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));
		Assert.Contains("'args.Name'", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact] // an updater built by a lambda the factory runs is built now too
	public async Task ConstantInsideANestedLambda_IsReported()
	{
		const string source = """
			using System;
			using System.Data;

			public static class App
			{
				public static object Rename = DataUpdater.Compile<Product, string>(args =>
				{
					Func<DataUpdater<Product>> build = () => DataUpdater.For<Product>().SetProperty(p => p.Name, args.Value);
					return (new Filter<Product>(), build());
				});
			}
			""";

		Assert.Equal("XDQ005", Assert.Single(await DiagnosticsAsync(source)).Id);
	}

	[Fact] // the static DataUpdater.SetProperty that starts an updater evaluates its constant now too
	public async Task StaticSetPropertyReadingTheSlot_IsReported()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Rename = DataUpdater.Compile<Product, string>(args => (
					new Filter<Product>(),
					DataUpdater.SetProperty<Product, string>(p => p.Name, args.Value)));

				public static object RenameComputed = DataUpdater.Compile<Product, string>(args => (
					new Filter<Product>(),
					DataUpdater.SetProperty<Product, string>(p => p.Name, p => args.Value)));
			}
			""";

		Assert.Equal("XDQ005", Assert.Single(await DiagnosticsAsync(source)).Id);
	}

	[Fact]
	public async Task ComputedValueReadingTheSlot_IsNotReported()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Rename = DataUpdater.Compile<Product, string>(args => (
					new Filter<Product>(),
					DataUpdater.For<Product>().SetProperty(p => p.Name, p => args.Value)));
			}
			""";

		Assert.Empty(await DiagnosticsAsync(source));
	}

	[Fact] // a constant that does not read the slot is fixed on purpose
	public async Task ConstantWithoutTheSlot_IsNotReported()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Rename = DataUpdater.Compile<Product, string>(args => (
					new Filter<Product>(),
					DataUpdater.For<Product>().SetProperty(p => p.Name, "fixed").SetProperty(p => p.Name, nameof(args.Value))));

				public static object Clear = DataUpdater.Compile<Product>(() => (
					new Filter<Product>(),
					DataUpdater.For<Product>().SetProperty(p => p.Price, 0m)));
			}
			""";

		Assert.Empty(await DiagnosticsAsync(source));
	}

	[Fact] // outside a Compile factory the constant overload is the ordinary one
	public async Task ConstantOutsideACompileFactory_IsNotReported()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static DataUpdater<Product> Rename(DataQueryArgs<string> args) =>
					DataUpdater.For<Product>().SetProperty(p => p.Name, args.Value);
			}
			""";

		Assert.Empty(await DiagnosticsAsync(source));
	}

	[Fact] // against Xpandables.Data itself, not stubs
	public async Task AgainstXpandablesData_TheConstantIsReported_TheComputedValueIsNot()
	{
		const string source = """
			using System.Data;

			public sealed class Item { public string Name { get; set; } = ""; }

			public static class App
			{
				public static CompiledDataUpdate<Item, string> Rename = DataUpdater.Compile<Item, string>(args => (
					DataQuery.For<Item>().Build(),
					DataUpdater.For<Item>().SetProperty(i => i.Name, args.Value)));

				public static CompiledDataUpdate<Item, string> RenameComputed = DataUpdater.Compile<Item, string>(args => (
					DataQuery.For<Item>().Build(),
					DataUpdater.For<Item>().SetProperty(i => i.Name, i => args.Value)));
			}
			""";

		string runtimeDirectory = System.IO.Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		MetadataReference[] references = [.. new[]
		{
			typeof(object).Assembly.Location,
			typeof(DataUpdater).Assembly.Location,
			typeof(Expression).Assembly.Location,
			typeof(System.Data.Common.DbDataReader).Assembly.Location,
			System.IO.Path.Combine(runtimeDirectory, "System.Runtime.dll"),
			System.IO.Path.Combine(runtimeDirectory, "System.Collections.dll"),
			System.IO.Path.Combine(runtimeDirectory, "netstandard.dll"),
		}.Distinct(StringComparer.OrdinalIgnoreCase).Select(path => MetadataReference.CreateFromFile(path))];
		CSharpCompilation compilation = CSharpCompilation.Create(
			"test",
			[CSharpSyntaxTree.ParseText(source)],
			references,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
		Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

		ImmutableArray<Diagnostic> diagnostics = await compilation
			.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new DataUpdaterCompileAnalyzer()))
			.GetAnalyzerDiagnosticsAsync();

		Diagnostic diagnostic = Assert.Single(diagnostics);
		Assert.Equal("XDQ005", diagnostic.Id);
		Assert.Equal("args.Value", diagnostic.Location.SourceTree!.ToString()[diagnostic.Location.SourceSpan.Start..diagnostic.Location.SourceSpan.End]);
	}

	[Fact]
	public async Task WithoutXpandablesData_NothingIsAnalyzed()
	{
		const string source = """
			public static class App
			{
				public static int Run() => 0;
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
			.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new DataUpdaterCompileAnalyzer()))
			.GetAnalyzerDiagnosticsAsync();
	}

	private static MetadataReference[] References()
	{
		var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
		{
			typeof(object).Assembly.Location,
			typeof(Expression).Assembly.Location,
			typeof(ValueTuple<,>).Assembly.Location,
		};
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
