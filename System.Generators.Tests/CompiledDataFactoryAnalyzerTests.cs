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
/// The factory of <c>DataQuery.Compile</c> and <c>DataUpdater.Compile</c> runs once: XDQ005 reports an argument it
/// evaluates, which would hold the placeholder for ever; XDQ006 a value that changes between calls, which would be fixed.
/// </summary>
public sealed class CompiledDataFactoryAnalyzerTests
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

			public sealed class DataQueryBuilder<TData>
			{
				public DataQueryBuilder<TData> Where(Expression<Func<TData, bool>> predicate) => this;
				public DataQueryBuilder<TData> Skip(int count) => this;
				public DataQueryBuilder<TData> Take(int count) => this;
			}

			public static class DataQuery
			{
				public static DataQueryBuilder<TData> For<TData>() => new();
				public static object Compile<TData, TArg>(Func<DataQueryArgs<TArg>, DataQueryBuilder<TData>> factory) => factory;
				public static object Compile<TData>(Func<DataQueryBuilder<TData>> factory) => factory;
			}

			public interface IDataQueryArgs { }
		}

		public sealed record RenameArgs(string Name) : System.Data.IDataQueryArgs;

		public sealed class Product
		{
			public string Name { get; set; } = "";
			public decimal Price { get; set; }
			public System.DateTime UpdatedOn { get; set; }
			public System.Guid Token { get; set; }
		}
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

	[Fact] // the value reaches the method already evaluated: whatever the method does with it, the slot is lost
	public async Task SlotPassedToAMethodTheFactoryCalls_IsReported()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Rename = DataUpdater.Compile<Product, string>(args => (new Filter<Product>(), Updater(args.Value)));

				private static DataUpdater<Product> Updater(string name) => DataUpdater.For<Product>().SetProperty(p => p.Name, p => name);
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));
		Assert.Equal("XDQ005", diagnostic.Id);
		Assert.Equal("args.Value", diagnostic.Location.SourceTree!.ToString()[diagnostic.Location.SourceSpan.Start..diagnostic.Location.SourceSpan.End]);
	}

	[Fact] // the argument object itself keeps its slots: a property read inside the method's expression is a parameter
	public async Task ArgumentObjectPassedToAMethod_IsNotReported()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Rename = DataUpdater.Compile<Product, string>(args => (new Filter<Product>(), Updater(args)));

				private static DataUpdater<Product> Updater(DataQueryArgs<string> args) =>
					DataUpdater.For<Product>().SetProperty(p => p.Name, p => args.Value);
			}
			""";

		Assert.Empty(await DiagnosticsAsync(source));
	}

	[Fact] // an expression capturing a local captures the placeholder the local holds
	public async Task QueryCapturingALocalHoldingTheSlot_IsReported()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Expensive = DataQuery.Compile<Product, decimal>(args =>
				{
					decimal min = args.Value;
					return DataQuery.For<Product>().Where(p => p.Price > min);
				});
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));
		Assert.Equal("XDQ005", diagnostic.Id);
		Assert.Contains("'min'", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.Contains("'args.Value'", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact] // the factory decides once, on the placeholder
	public async Task QueryBranchingOnTheSlot_IsReported()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Priced = DataQuery.Compile<Product, decimal>(args =>
				{
					if (args.Value > 0)
					{
						return DataQuery.For<Product>().Where(p => p.Price > args.Value);
					}

					return DataQuery.For<Product>();
				});
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));
		Assert.Contains("'args.Value > 0'", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact] // an int slot pages through its marker, directly or through a local; inside the tree it is a parameter
	public async Task QueryPagingOrFilteringOnTheSlot_IsNotReported()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Paged = DataQuery.Compile<Product, int>(args =>
				{
					int size = args.Value;
					return DataQuery.For<Product>().Where(p => p.Price > args.Value).Skip(args.Value).Take(size);
				});
			}
			""";

		Assert.Empty(await DiagnosticsAsync(source));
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

	[Fact] // outside a Compile factory the values are evaluated on every call
	public async Task OutsideACompileFactory_NothingIsReported()
	{
		const string source = """
			using System;
			using System.Data;

			public static class App
			{
				public static DataUpdater<Product> Rename(DataQueryArgs<string> args) =>
					DataUpdater.For<Product>().SetProperty(p => p.Name, args.Value).SetProperty(p => p.UpdatedOn, p => DateTime.UtcNow);
			}
			""";

		Assert.Empty(await DiagnosticsAsync(source));
	}

	[Fact] // even inside a computed value: the statement is produced once
	public async Task ChangingValueInAComputedValue_IsReported()
	{
		const string source = """
			using System;
			using System.Data;

			public static class App
			{
				public static object Touch = DataUpdater.Compile<Product, string>(args => (
					new Filter<Product>(),
					DataUpdater.For<Product>().SetProperty(p => p.Name, p => args.Value).SetProperty(p => p.UpdatedOn, p => DateTime.UtcNow)));
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));
		Assert.Equal("XDQ006", diagnostic.Id);
		Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
		Assert.Contains("'DateTime.UtcNow'", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact] // in a query, through a local, from a TimeProvider, with no argument at all
	public async Task ChangingValuesInAQuery_AreReported()
	{
		const string source = """
			using System;
			using System.Data;

			public static class App
			{
				public static object Recent = DataQuery.Compile<Product>(() =>
				{
					DateTimeOffset now = DateTimeOffset.UtcNow;
					return DataQuery.For<Product>()
						.Where(p => p.UpdatedOn > now.UtcDateTime && p.Token != Guid.NewGuid())
						.Where(p => p.UpdatedOn < TimeProvider.System.GetUtcNow().UtcDateTime);
				});
			}
			""";

		string[] reported = [.. (await DiagnosticsAsync(source)).Select(d => $"{d.Id} {d.Location.SourceTree!.ToString()[d.Location.SourceSpan.Start..d.Location.SourceSpan.End]}")];

		Assert.Equal(["XDQ006 DateTimeOffset.UtcNow", "XDQ006 Guid.NewGuid()", "XDQ006 TimeProvider.System.GetUtcNow()"], reported.OrderBy(r => r, StringComparer.Ordinal));
	}

	[Fact] // against Xpandables.Data itself, not stubs
	public async Task AgainstXpandablesData_ArgumentsReadNowAndChangingValuesAreReported()
	{
		const string source = """
			using System;
			using System.Data;

			public sealed class Item { public string Name { get; set; } = ""; public DateTime On { get; set; } }

			public static class App
			{
				public static CompiledDataUpdate<Item, string> Rename = DataUpdater.Compile<Item, string>(args => (
					DataQuery.For<Item>().Build(),
					DataUpdater.For<Item>().SetProperty(i => i.Name, args.Value)));

				public static CompiledDataUpdate<Item, string> RenameComputed = DataUpdater.Compile<Item, string>(args => (
					DataQuery.For<Item>().Build(),
					DataUpdater.For<Item>().SetProperty(i => i.Name, i => args.Value)));

				public static CompiledDataQuery<Item, string, Item> Named = DataQuery.Compile<Item, string, Item>(args =>
				{
					string name = args.Value;
					return DataQuery.For<Item>().Where(i => i.Name == name && i.On < DateTime.UtcNow).Build();
				});

				public static CompiledDataQuery<Item, int, Item> Paged = DataQuery.Compile<Item, int, Item>(args =>
					DataQuery.For<Item>().Where(i => i.Name.Length > args.Value).OrderBy(i => i.Name).Skip(args.Value).Take(args.Value).Build());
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
			.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new CompiledDataFactoryAnalyzer()))
			.GetAnalyzerDiagnosticsAsync();

		string[] reported = [.. diagnostics.Select(d => $"{d.Id} {d.Location.SourceTree!.ToString()[d.Location.SourceSpan.Start..d.Location.SourceSpan.End]}")];
		Assert.Equal(["XDQ005 args.Value", "XDQ005 name", "XDQ006 DateTime.UtcNow"], reported.OrderBy(r => r, StringComparer.Ordinal));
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
			.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new CompiledDataFactoryAnalyzer()))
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
