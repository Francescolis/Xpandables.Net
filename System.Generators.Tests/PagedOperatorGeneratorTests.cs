namespace System.Generators.Tests;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

/// <summary>
/// Covers <see cref="PagedOperatorGenerator"/> over stub compilations: a small <c>AsyncEnumerable</c> stands in for
/// the BCL, so each test controls exactly which operators exist and which are written by hand.
/// </summary>
public sealed class PagedOperatorGeneratorTests
{
	/// <summary>The paged surface and the helpers generated code binds to (System.AsyncPaged in production).</summary>
	private const string PagedStubs = """
		#nullable enable
		namespace System.Collections.Generic
		{
			public interface IAsyncPagedEnumerable<out T> : IAsyncEnumerable<T> { }
			public interface IOrderedAsyncPagedEnumerable<out T> : IAsyncPagedEnumerable<T> { }
		}

		namespace System.Linq
		{
			[System.AttributeUsage(System.AttributeTargets.Class)]
			internal sealed class OwnsPagedOperatorsAttribute(params string[] names) : System.Attribute
			{
				public string[] Names { get; } = names;
			}

			internal static class PagedOperators
			{
				internal static System.Collections.Generic.IAsyncPagedEnumerable<TResult> Project<TSource, TResult>(
					System.Collections.Generic.IAsyncPagedEnumerable<TSource> source,
					System.Collections.Generic.IAsyncEnumerable<TResult> result) => throw null!;

				internal static System.Collections.Generic.IAsyncPagedEnumerable<TResult> Wrap<TSource, TResult>(
					System.Collections.Generic.IAsyncPagedEnumerable<TSource> source,
					System.Collections.Generic.IAsyncEnumerable<TResult> result) => throw null!;

				internal static System.Collections.Generic.IOrderedAsyncPagedEnumerable<T> WrapOrdered<T>(
					System.Collections.Generic.IAsyncPagedEnumerable<T> source,
					IOrderedAsyncEnumerable<T> ordered) => throw null!;
			}
		}
		""";

	/// <summary>A BCL stand-in covering every shape the emitter must reproduce.</summary>
	private const string BclStubs = """
		#nullable enable
		using System.Collections.Generic;
		using System.Threading;
		using System.Threading.Tasks;

		namespace System.Linq
		{
			public interface IOrderedAsyncEnumerable<out TElement> : IAsyncEnumerable<TElement>
			{
				IOrderedAsyncEnumerable<TElement> CreateOrderedAsyncEnumerable<TKey>(Func<TElement, TKey> keySelector, IComparer<TKey>? comparer, bool descending);
			}

			public static class AsyncEnumerable
			{
				public static IAsyncEnumerable<TSource> Where<TSource>(this IAsyncEnumerable<TSource> source, Func<TSource, bool> predicate) => throw null!;
				public static IAsyncEnumerable<TSource> Take<TSource>(this IAsyncEnumerable<TSource> source, int count) => throw null!;
				public static IAsyncEnumerable<TResult> Cast<TResult>(this IAsyncEnumerable<object?> source) => throw null!;
				public static IAsyncEnumerable<TSource?> DefaultIfEmpty<TSource>(this IAsyncEnumerable<TSource> source) => throw null!;
				public static IAsyncEnumerable<(TFirst First, TSecond Second)> Zip<TFirst, TSecond>(this IAsyncEnumerable<TFirst> first, IAsyncEnumerable<TSecond> second) => throw null!;
				public static IAsyncEnumerable<TSource> Pad<TSource>(this IAsyncEnumerable<TSource> source, int count = 3, string label = "x", StringComparison mode = StringComparison.Ordinal, params TSource[] values) => throw null!;
				public static IAsyncEnumerable<KeyValuePair<TKey, int>> CountBy<TSource, TKey>(this IAsyncEnumerable<TSource> source, Func<TSource, CancellationToken, ValueTask<TKey>> keySelector, IEqualityComparer<TKey>? keyComparer = null) where TKey : notnull => throw null!;
				public static IOrderedAsyncEnumerable<TSource> OrderBy<TSource, TKey>(this IAsyncEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer = null) => throw null!;
				public static IOrderedAsyncEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedAsyncEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer = null) => throw null!;
				public static IAsyncEnumerable<TSource> Shuffle<TSource>(this IAsyncEnumerable<TSource> source) => throw null!;
				public static ValueTask<int> CountAsync<TSource>(this IAsyncEnumerable<TSource> source, CancellationToken cancellationToken = default) => throw null!;
			}
		}
		""";

	/// <summary>The owning classes; ThenBy (an ordered receiver, never generatable) is written by hand.</summary>
	private const string Owners = """
		#nullable enable
		using System.Collections.Generic;

		namespace System.Linq
		{
			[OwnsPagedOperators("Where", "Take", "Cast", "DefaultIfEmpty", "Zip", "Pad", "CountBy")]
			public static partial class SetExtensions
			{
			}

			[OwnsPagedOperators("OrderBy", "ThenBy")]
			public static partial class OrderingExtensions
			{
				public static IOrderedAsyncPagedEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer) => throw null!;
			}
		}
		""";

	private const string OwnersWithoutThenBy = """
		namespace System.Linq
		{
			[OwnsPagedOperators("Where", "Take", "Cast", "DefaultIfEmpty", "Zip", "Pad", "CountBy")]
			public static partial class SetExtensions
			{
			}

			[OwnsPagedOperators("OrderBy", "ThenBy")]
			public static partial class OrderingExtensions
			{
			}
		}
		""";

	[Fact] // the plan step is tracked, so its caching is checked
	public void UnrelatedEdit_KeepsThePlanUnchanged()
	{
		CSharpParseOptions parseOptions = new(LanguageVersion.Latest, DocumentationMode.Diagnose);
		var compilation = CSharpCompilation.Create(
			"Xpandables.AsyncPaged",
			new[] { PagedStubs, BclStubs, Owners }.Select((s, i) => CSharpSyntaxTree.ParseText(s, parseOptions, path: $"Source{i}.cs")),
			GetReferences(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
		GeneratorDriver driver = CSharpGeneratorDriver
			.Create(
				[new PagedOperatorGenerator().AsSourceGenerator()],
				parseOptions: parseOptions,
				driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true))
			.RunGenerators(compilation);

		GeneratorRunResult result = driver
			.RunGenerators(compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("namespace Other { internal static class Unrelated { } }", parseOptions)))
			.GetRunResult().Results[0];

		IncrementalGeneratorRunStep[] steps = [.. result.TrackedSteps["PagedOperatorPlan"], .. result.TrackedOutputSteps.SelectMany(step => step.Value)];
		Assert.NotEmpty(steps);
		Assert.All(
			steps.SelectMany(step => step.Outputs),
			output => Assert.True(
				output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
				$"step output was {output.Reason}"));
	}

	[Fact]
	public void CompleteSurface_ReportsNoDiagnostic()
	{
		(GeneratorDriverRunResult result, _) = Run(PagedStubs, BclStubs, Owners);

		Assert.Empty(result.Diagnostics);
	}

	[Fact]
	public void OrderedReceiverWithoutHandWrittenOverload_ReportsXPG001AtTheOwner()
	{
		(GeneratorDriverRunResult result, _) = Run(PagedStubs, BclStubs, OwnersWithoutThenBy);

		Diagnostic diagnostic = Assert.Single(result.Diagnostics);
		Assert.Equal("XPG001", diagnostic.Id);
		Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
		Assert.Equal(
			"AsyncEnumerable.ThenBy<TSource, TKey>(IOrderedAsyncEnumerable<TSource>, Func<TSource, TKey>, IComparer<TKey>?) returns a sequence but has no paged overload and cannot be generated: its receiver is IOrderedAsyncEnumerable<T>, which IOrderedAsyncPagedEnumerable<T> does not implement. Declare it by hand in System.AsyncPaged/System.Linq.",
			diagnostic.GetMessage(CultureInfo.InvariantCulture));
		Assert.Equal("Owners.cs", diagnostic.Location.GetLineSpan().Path);
		Assert.Equal(7, diagnostic.Location.GetLineSpan().StartLinePosition.Line);
	}

	[Fact]
	public void NonPartialOwner_ReportsXPG002()
	{
		string owners = Owners.Replace("public static partial class SetExtensions", "public static class SetExtensions", StringComparison.Ordinal);

		(GeneratorDriverRunResult result, _) = Run(PagedStubs, BclStubs, owners);

		Diagnostic diagnostic = Assert.Single(result.Diagnostics);
		Assert.Equal("XPG002", diagnostic.Id);
		Assert.Equal(
			"'SetExtensions' owns 'Where, Take, Cast, DefaultIfEmpty, Zip, Pad, CountBy' but is not partial; mark it partial",
			diagnostic.GetMessage(CultureInfo.InvariantCulture));
		Assert.Equal("Owners.cs", diagnostic.Location.GetLineSpan().Path);
	}

	[Fact]
	public void MissingAsyncEnumerable_ReportsXPG003()
	{
		(GeneratorDriverRunResult result, _) = Run(PagedStubs, Owners);

		Assert.Contains(result.Diagnostics, static d =>
			d.Id == "XPG003"
			&& d.GetMessage(CultureInfo.InvariantCulture) == "'System.Linq.AsyncEnumerable' was not found in the compilation; paged operators cannot be generated"
			&& d.Location == Location.None);
	}

	[Fact]
	public void MissingOwnerAttribute_GetsNothing()
	{
		string paged = PagedStubs.Replace("OwnsPagedOperatorsAttribute", "SomethingElseAttribute", StringComparison.Ordinal);

		(GeneratorDriverRunResult result, _) = Run(paged, BclStubs);

		Assert.Empty(result.Diagnostics);
		Assert.Empty(result.GeneratedTrees);
	}

	[Fact]
	public void IsRegistered() =>
		Assert.NotNull(typeof(PagedOperatorGenerator).GetCustomAttribute<GeneratorAttribute>());

	[Fact]
	public void UnrelatedCompilation_GetsNothing()
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			"Unrelated",
			[CSharpSyntaxTree.ParseText("namespace App { public sealed class Plain { } }")],
			[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

		GeneratorDriverRunResult result = CSharpGeneratorDriver.Create(new PagedOperatorGenerator()).RunGenerators(compilation).GetRunResult();

		Assert.Empty(result.Diagnostics);
		Assert.Empty(result.GeneratedTrees);
	}

	[Fact]
	public void ConsumerOfAsyncPaged_GetsNothing()
	{
		string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		MetadataReference[] references =
		[
			.. new[]
			{
				typeof(object).Assembly.Location,
				typeof(AsyncEnumerable).Assembly.Location,
				typeof(IAsyncPagedEnumerable<>).Assembly.Location,
				Path.Combine(runtime, "System.Runtime.dll"),
				Path.Combine(runtime, "System.Collections.dll"),
				Path.Combine(runtime, "netstandard.dll"),
			}.Distinct(StringComparer.OrdinalIgnoreCase).Select(static path => MetadataReference.CreateFromFile(path)),
		];
		CSharpCompilation compilation = CSharpCompilation.Create(
			"Consumer",
			[CSharpSyntaxTree.ParseText("using System.Collections.Generic; namespace App { public sealed class Uses { public IAsyncPagedEnumerable<int>? Items { get; set; } } }")],
			references,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

		GeneratorDriverRunResult result = CSharpGeneratorDriver.Create(new PagedOperatorGenerator()).RunGenerators(compilation).GetRunResult();

		Assert.Empty(result.Diagnostics);
		Assert.Empty(result.GeneratedTrees);
	}

	[Fact]
	public void NameClaimedByTwoClasses_ReportsXPG004()
	{
		const string second = """
			namespace System.Linq
			{
				[OwnsPagedOperators("Where")]
				public static partial class PaginationExtensions
				{
				}
			}
			""";

		(GeneratorDriverRunResult result, _) = Run(PagedStubs, BclStubs, Owners, second);

		Diagnostic diagnostic = Assert.Single(result.Diagnostics);
		Assert.Equal("XPG004", diagnostic.Id);
		Assert.Equal("'Where' is claimed by both 'PaginationExtensions' and 'SetExtensions'", diagnostic.GetMessage(CultureInfo.InvariantCulture));
	}

	[Fact]
	public void AnyError_EmitsNothing()
	{
		(GeneratorDriverRunResult result, _) = Run(PagedStubs, BclStubs, OwnersWithoutThenBy);

		Assert.NotEmpty(result.Diagnostics);
		Assert.Empty(result.GeneratedTrees);
	}

	[Fact]
	public void Operators_AreRoutedToTheirOwnerFile_AndUnownedOnesToTheFallbackClass()
	{
		(GeneratorDriverRunResult result, _) = Run(PagedStubs, BclStubs, Owners);

		Assert.Equal(
			["OrderingExtensions.PagedOperators.g.cs", "PagedOperatorExtensions.PagedOperators.g.cs", "SetExtensions.PagedOperators.g.cs"],
			result.Results.Single().GeneratedSources.Select(static s => s.HintName).OrderBy(static h => h, StringComparer.Ordinal));

		string fallback = GetSource(result, "PagedOperatorExtensions.PagedOperators.g.cs");
		Assert.Contains("/// <summary>Paged overloads of <see cref=\"global::System.Linq.AsyncEnumerable\"/> operators that no class owns yet.</summary>\r\npublic static partial class PagedOperatorExtensions\r\n", fallback, StringComparison.Ordinal);
		Assert.Contains(" Shuffle<TSource>(", fallback, StringComparison.Ordinal);
	}

	[Fact]
	public void GeneratedFile_HasTheHeaderAndCrlfLineEndings()
	{
		(GeneratorDriverRunResult result, _) = Run(PagedStubs, BclStubs, Owners);

		string text = GetSource(result, "SetExtensions.PagedOperators.g.cs");

		Assert.StartsWith("// <auto-generated/>\r\n#nullable enable\r\n\r\nnamespace System.Linq;\r\n\r\npublic static partial class SetExtensions\r\n{\r\n", text, StringComparison.Ordinal);
		Assert.EndsWith("}\r\n", text, StringComparison.Ordinal);
		Assert.DoesNotContain("\n", text.Replace("\r\n", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
	}

	[Fact]
	public void Methods_AreOrderedByNameThenKey_AndForwardThroughWrap()
	{
		(GeneratorDriverRunResult result, _) = Run(PagedStubs, BclStubs, Owners);

		string set = GetSource(result, "SetExtensions.PagedOperators.g.cs");
		string[] names = ["Cast<", "CountBy<", "DefaultIfEmpty<", "Pad<", "Take<", "Where<", "Zip<"];
		int[] positions = [.. names.Select(n => set.IndexOf(" " + n, StringComparison.Ordinal))];
		Assert.All(positions, static p => Assert.True(p > 0));
		Assert.Equal(positions.OrderBy(static p => p), positions);

		Assert.Contains(
			"\t/// <inheritdoc cref=\"global::System.Linq.AsyncEnumerable.Where{TSource}(global::System.Collections.Generic.IAsyncEnumerable{TSource}, global::System.Func{TSource, bool})\"/>\r\n"
			+ "\t/// <remarks>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</remarks>\r\n"
			+ "\tpublic static global::System.Collections.Generic.IAsyncPagedEnumerable<TSource> Where<TSource>(\r\n"
			+ "\t\tthis global::System.Collections.Generic.IAsyncPagedEnumerable<TSource> source,\r\n"
			+ "\t\tglobal::System.Func<TSource, bool> predicate) =>\r\n"
			+ "\t\tglobal::System.Linq.PagedOperators.Wrap(source,\r\n"
			+ "\t\t\tglobal::System.Linq.AsyncEnumerable.Where<TSource>(source, predicate));\r\n",
			set,
			StringComparison.Ordinal);

		Assert.Contains(
			"\t\tglobal::System.Collections.Generic.IEqualityComparer<TKey>? keyComparer = null)\r\n"
			+ "\t\twhere TKey : notnull =>\r\n",
			set,
			StringComparison.Ordinal);

		string ordering = GetSource(result, "OrderingExtensions.PagedOperators.g.cs");
		Assert.Contains(
			"\t\tglobal::System.Linq.PagedOperators.WrapOrdered(source,\r\n"
			+ "\t\t\tglobal::System.Linq.AsyncEnumerable.OrderBy<TSource, TKey>(source, keySelector, comparer));\r\n",
			ordering,
			StringComparison.Ordinal);
	}

	[Fact]
	public void Projections_ForwardThroughProject()
	{
		(GeneratorDriverRunResult result, _) = Run(PagedStubs, BclStubs, Owners);

		string set = GetSource(result, "SetExtensions.PagedOperators.g.cs");

		Assert.Contains(
			"\t/// <remarks>The returned sequence exposes the source's pagination unchanged: the operator keeps the source's items one for one, in order.</remarks>\r\n"
			+ "\tpublic static global::System.Collections.Generic.IAsyncPagedEnumerable<TResult> Cast<TResult>(\r\n",
			set,
			StringComparison.Ordinal);
		Assert.Contains(
			"\t\tglobal::System.Linq.PagedOperators.Project(source,\r\n"
			+ "\t\t\tglobal::System.Linq.AsyncEnumerable.Cast<TResult>(source));\r\n",
			set,
			StringComparison.Ordinal);
	}

	[Fact]
	public void HandWrittenOverload_WithOtherParameterNames_SuppressesExactlyThatOverload()
	{
		const string handWritten = """
			namespace System.Linq
			{
				public static partial class SetExtensions
				{
					public static System.Collections.Generic.IAsyncPagedEnumerable<T> Take<T>(this System.Collections.Generic.IAsyncPagedEnumerable<T> items, int n) => throw null!;
				}
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(PagedStubs, BclStubs, Owners, handWritten);

		string set = GetSource(result, "SetExtensions.PagedOperators.g.cs");
		Assert.DoesNotContain(" Take<", set, StringComparison.Ordinal);
		Assert.Contains(" Where<TSource>(", set, StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void EmittedSignatures_EqualTheBclSignatures()
	{
		(GeneratorDriverRunResult result, Compilation output) = Run(PagedStubs, BclStubs, Owners);

		INamedTypeSymbol bcl = output.GetTypeByMetadataName("System.Linq.AsyncEnumerable")!;
		string[] expected = [.. bcl.GetMembers().OfType<IMethodSymbol>()
			.Where(static m => m.Name is not ("ThenBy" or "CountAsync"))
			.Select(static m => SubstituteReceiverAndReturn(m.ToDisplayString(SignatureFormat)))
			.OrderBy(static s => s, StringComparer.Ordinal)];

		string[] actual = [.. result.GeneratedTrees
			.SelectMany(static tree => tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
			.Select(declaration => output.GetSemanticModel(declaration.SyntaxTree).GetDeclaredSymbol(declaration)!.ToDisplayString(SignatureFormat))
			.OrderBy(static s => s, StringComparer.Ordinal)];

		Assert.Equal(expected, actual);
	}

	[Fact]
	public void GeneratedCode_Compiles_AndItsCrefsResolve()
	{
		(GeneratorDriverRunResult result, Compilation output) = Run(PagedStubs, BclStubs, Owners);

		// The trees are parsed with DocumentationMode.Diagnose: an unresolvable cref is warning CS1574.
		AssertCompiles(result, output);
	}

	[Fact]
	public void RealBclSurface_GeneratesEveryOverloadButTheThenByFamily_AndItCompiles()
	{
		const string owners = """
			#nullable enable
			using System.Collections.Generic;
			using System.Threading;
			using System.Threading.Tasks;

			namespace System.Linq
			{
				[OwnsPagedOperators("AggregateBy", "CountBy", "Index", "Shuffle")] public static partial class AggregationExtensions { }
				[OwnsPagedOperators("GroupBy")] public static partial class GroupingExtensions { }
				[OwnsPagedOperators("GroupJoin", "Join")] public static partial class JoinExtensions { }
				[OwnsPagedOperators("LeftJoin", "RightJoin", "FullJoin")] public static partial class OuterJoinExtensions { }
				[OwnsPagedOperators("Chunk", "Skip", "SkipLast", "SkipWhile", "Take", "TakeLast", "TakeWhile", "Where")] public static partial class PaginationExtensions { }
				[OwnsPagedOperators("Select")] public static partial class ProjectionExtensions { }
				[OwnsPagedOperators("ExceptBy", "IntersectBy", "UnionBy")] public static partial class SetByExtensions { }
				[OwnsPagedOperators("Append", "Cast", "Concat", "DefaultIfEmpty", "Distinct", "DistinctBy", "Except", "Intersect", "OfType", "Prepend", "Union", "Zip")] public static partial class SetExtensions { }
				[OwnsPagedOperators("SelectMany")] public static partial class TransformationExtensions { }

				[OwnsPagedOperators("Order", "OrderDescending", "OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending", "Reverse")]
				public static partial class OrderingExtensions
				{
					public static IOrderedAsyncPagedEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer = null) => throw null!;
					public static IOrderedAsyncPagedEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, CancellationToken, ValueTask<TKey>> keySelector, IComparer<TKey>? comparer = null) => throw null!;
					public static IOrderedAsyncPagedEnumerable<TSource> ThenByDescending<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer = null) => throw null!;
					public static IOrderedAsyncPagedEnumerable<TSource> ThenByDescending<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, CancellationToken, ValueTask<TKey>> keySelector, IComparer<TKey>? comparer = null) => throw null!;
				}
			}
			""";

		CSharpParseOptions parseOptions = new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.Diagnose);
		var compilation = CSharpCompilation.Create(
			"Xpandables.AsyncPaged",
			[CSharpSyntaxTree.ParseText(PagedStubs, parseOptions), CSharpSyntaxTree.ParseText(owners, parseOptions)],
			TrustedPlatformReferences(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

		GeneratorDriver driver = CSharpGeneratorDriver
			.Create([new PagedOperatorGenerator().AsSourceGenerator()], parseOptions: parseOptions)
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
		GeneratorDriverRunResult result = driver.GetRunResult();

		Assert.Empty(result.Diagnostics);
		AssertCompiles(result, output);

		INamedTypeSymbol bcl = output.GetTypeByMetadataName("System.Linq.AsyncEnumerable")!;
		string[] expected = [.. bcl.GetMembers().OfType<IMethodSymbol>()
			.Where(static m => m.DeclaredAccessibility == Accessibility.Public && m.Parameters.Length > 0
				&& m.Name is not ("ThenBy" or "ThenByDescending")
				&& m.Parameters[0].Type.OriginalDefinition.ToDisplayString() is "System.Collections.Generic.IAsyncEnumerable<T>"
				&& m.ReturnType.OriginalDefinition.ToDisplayString() is "System.Collections.Generic.IAsyncEnumerable<T>" or "System.Linq.IOrderedAsyncEnumerable<TElement>")
			.Select(static m => SubstituteReceiverAndReturn(m.ToDisplayString(SignatureFormat)))
			.OrderBy(static s => s, StringComparer.Ordinal)];

		string[] actual = [.. result.GeneratedTrees
			.SelectMany(static tree => tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
			.Select(declaration => output.GetSemanticModel(declaration.SyntaxTree).GetDeclaredSymbol(declaration)!.ToDisplayString(SignatureFormat))
			.OrderBy(static s => s, StringComparer.Ordinal)];

		// 89 in the .NET 10 reference pack; .NET 11 adds 12 (FullJoin, and tuple-returning Join, GroupJoin, LeftJoin and RightJoin).
		Assert.Equal(101, actual.Length);
		Assert.Equal(expected, actual);
	}

	[Fact]
	public void Normalize_DistinguishesNestedTypeKeysByContainingTypeArguments()
	{
		const string bcl = """
			#nullable enable
			using System.Collections.Generic;

			namespace System.Linq
			{
				public interface IOrderedAsyncEnumerable<out TElement> : IAsyncEnumerable<TElement>
				{
					IOrderedAsyncEnumerable<TElement> CreateOrderedAsyncEnumerable<TKey>(Func<TElement, TKey> keySelector, IComparer<TKey>? comparer, bool descending);
				}

				public class Outer<T>
				{
					public class Inner { }
				}

				public static class AsyncEnumerable
				{
					public static IAsyncEnumerable<TSource> Nested<TSource>(this IAsyncEnumerable<TSource> source, Outer<int>.Inner value) => throw null!;
				}
			}
			""";

		const string owners = """
			namespace System.Linq
			{
				[OwnsPagedOperators("Nested")]
				public static partial class SetExtensions
				{
					public static System.Collections.Generic.IAsyncPagedEnumerable<T> Nested<T>(this System.Collections.Generic.IAsyncPagedEnumerable<T> source, Outer<string>.Inner value) => throw null!;
				}
			}
			""";

		(GeneratorDriverRunResult result, _) = Run(PagedStubs, bcl, owners);

		Assert.Empty(result.Diagnostics);
		string generated = GetSource(result, "SetExtensions.PagedOperators.g.cs");
		Assert.Contains(" Nested<TSource>(", generated, StringComparison.Ordinal);
	}

	private static readonly SymbolDisplayFormat SignatureFormat = SymbolDisplayFormat.FullyQualifiedFormat
		.WithMemberOptions(SymbolDisplayMemberOptions.IncludeType | SymbolDisplayMemberOptions.IncludeParameters)
		.WithParameterOptions(
			SymbolDisplayParameterOptions.IncludeExtensionThis
			| SymbolDisplayParameterOptions.IncludeParamsRefOut
			| SymbolDisplayParameterOptions.IncludeType
			| SymbolDisplayParameterOptions.IncludeName
			| SymbolDisplayParameterOptions.IncludeDefaultValue)
		.WithGenericsOptions(SymbolDisplayGenericsOptions.IncludeTypeParameters | SymbolDisplayGenericsOptions.IncludeTypeConstraints)
		.AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

	/// <summary>Turns a BCL signature into the expected paged one: only the return type and the receiver change.</summary>
	private static string SubstituteReceiverAndReturn(string signature)
	{
		const string Sequence = "global::System.Collections.Generic.IAsyncEnumerable<";
		const string Ordered = "global::System.Linq.IOrderedAsyncEnumerable<";
		const string Paged = "global::System.Collections.Generic.IAsyncPagedEnumerable<";
		const string OrderedPaged = "global::System.Collections.Generic.IOrderedAsyncPagedEnumerable<";

		string text = signature.StartsWith(Sequence, StringComparison.Ordinal) ? Paged + signature[Sequence.Length..]
			: signature.StartsWith(Ordered, StringComparison.Ordinal) ? OrderedPaged + signature[Ordered.Length..]
			: signature;

		return text.Replace("(this " + Sequence, "(this " + Paged, StringComparison.Ordinal);
	}

	private static string GetSource(GeneratorDriverRunResult result, string hintName) =>
		result.Results.Single().GeneratedSources.Single(s => s.HintName == hintName).SourceText.ToString();

	/// <summary>No error anywhere, and no warning in the generated files (including CS1574 for a bad cref).</summary>
	private static void AssertCompiles(GeneratorDriverRunResult result, Compilation output)
	{
		Diagnostic[] problems = [.. output.GetDiagnostics().Where(d =>
			d.Severity == DiagnosticSeverity.Error
			|| (d.Severity == DiagnosticSeverity.Warning && d.Location.SourceTree is { } tree && result.GeneratedTrees.Contains(tree)))];

		Assert.True(problems.Length == 0, string.Join(Environment.NewLine, problems.Select(static p => p.ToString())));
	}

	private static (GeneratorDriverRunResult Result, Compilation Output) Run(params string[] sources)
	{
		CSharpParseOptions parseOptions = new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.Diagnose);

		var compilation = CSharpCompilation.Create(
			"Xpandables.AsyncPaged",
			sources.Select((s, i) => CSharpSyntaxTree.ParseText(s, parseOptions, path: s.Contains("class SetExtensions", StringComparison.Ordinal) ? "Owners.cs" : $"Source{i}.cs")),
			GetReferences(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

		GeneratorDriver driver = CSharpGeneratorDriver
			.Create([new PagedOperatorGenerator().AsSourceGenerator()], parseOptions: parseOptions)
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);

		return (driver.GetRunResult(), output);
	}

	/// <summary>
	/// The test process's own framework assemblies — the real <c>System.Linq.AsyncEnumerable</c> included — minus
	/// the Xpandables assemblies: the test references Xpandables.AsyncPaged (through System.Handlers), whose types
	/// must not collide with the sources or stubs compiled here.
	/// </summary>
	private static IEnumerable<MetadataReference> TrustedPlatformReferences() =>
		((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
			.Split(Path.PathSeparator)
			.Where(static p => !Path.GetFileName(p).StartsWith("Xpandables.", StringComparison.OrdinalIgnoreCase))
			.Select(static p => MetadataReference.CreateFromFile(p));

	/// <summary>
	/// The core library only: <c>IAsyncEnumerable&lt;T&gt;</c> and the delegate, comparer and tuple types live there,
	/// while the real <c>System.Linq.AsyncEnumerable</c> assembly is left out so the stub is the only BCL surface.
	/// </summary>
	private static MetadataReference[] GetReferences()
	{
		var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { typeof(object).Assembly.Location };
		foreach (string name in new[] { "netstandard", "System.Runtime" })
		{
			paths.Add(Assembly.Load(name).Location);
		}

		return [.. paths.Select(static p => MetadataReference.CreateFromFile(p))];
	}

	// ---- The operators generated from the System.AsyncPaged sources ----------------------------------------------

	private static readonly string[] ImplicitUsings =
		["System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading", "System.Threading.Tasks"];

	/// <summary>
	/// Runs the generator over the System.AsyncPaged sources, as the library's build does, and checks that it emits
	/// the operators with no diagnostic and that they compile with the hand-written sources. The public-API snapshot of
	/// System.AsyncPaged pins their surface.
	/// </summary>
	[Fact]
	public void GeneratedPagedOperators_CompileWithTheSources()
	{
		string sourceDir = Path.GetFullPath(Metadata("AsyncPagedSourceDir"));

		CSharpParseOptions parseOptions = new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.Diagnose)
			.WithPreprocessorSymbols("NET", "NET10_0", "NET10_0_OR_GREATER");

		Compilation input = RunSystemTextJsonGenerator(CreateInput(sourceDir, parseOptions), parseOptions);

		GeneratorDriver driver = CSharpGeneratorDriver
			.Create([new PagedOperatorGenerator().AsSourceGenerator()], parseOptions: parseOptions)
			.RunGeneratorsAndUpdateCompilation(input, out Compilation output, out ImmutableArray<Diagnostic> generatorDiagnostics);

		Assert.True(generatorDiagnostics.IsEmpty, "PagedOperatorGenerator reported:" + Environment.NewLine + Describe(generatorDiagnostics));

		GeneratorRunResult run = driver.GetRunResult().Results.Single();
		ImmutableArray<Diagnostic> problems = [.. output.GetDiagnostics().Where(d =>
			d.Severity == DiagnosticSeverity.Error
			|| (d.Severity == DiagnosticSeverity.Warning && d.Location.SourceTree is { } tree && run.GeneratedSources.Any(s => s.SyntaxTree == tree)))];
		Assert.True(problems.IsEmpty, "The generated operators do not compile with the hand-written sources:" + Environment.NewLine + Describe(problems));

		// One file per owning class, and none for the fallback class: every operator is owned. Also guards against a
		// vacuous pass when the source directory resolves to a folder without the System.AsyncPaged sources.
		string[] owners =
		[
			"AggregationExtensions", "GroupingExtensions", "JoinExtensions", "OrderingExtensions", "OuterJoinExtensions",
			"PaginationExtensions", "ProjectionExtensions", "SetByExtensions", "SetExtensions", "TransformationExtensions",
		];
		Assert.Equal(
			owners.Select(static o => o + ".PagedOperators.g.cs").OrderBy(static h => h, StringComparer.Ordinal),
			run.GeneratedSources.Select(static s => s.HintName).OrderBy(static h => h, StringComparer.Ordinal));
	}

	private static string Metadata(string key) =>
		typeof(PagedOperatorGeneratorTests).Assembly
			.GetCustomAttributes<AssemblyMetadataAttribute>()
			.Single(a => a.Key == key)
			.Value!;

	private static CSharpCompilation CreateInput(string sourceDir, CSharpParseOptions parseOptions)
	{
		string[] excluded =
		[
			Path.Combine(sourceDir, "bin") + Path.DirectorySeparatorChar,
			Path.Combine(sourceDir, "obj") + Path.DirectorySeparatorChar,
		];

		IEnumerable<SyntaxTree> sources = Directory.EnumerateFiles(sourceDir, "*.cs", SearchOption.AllDirectories)
			.Where(p => !excluded.Any(e => p.StartsWith(e, StringComparison.OrdinalIgnoreCase)))
			.OrderBy(static p => p, StringComparer.Ordinal)
			.Select(p => CSharpSyntaxTree.ParseText(File.ReadAllText(p), parseOptions, path: p, encoding: Encoding.UTF8));

		SyntaxTree globalUsings = CSharpSyntaxTree.ParseText(
			string.Concat(ImplicitUsings.Select(static u => $"global using global::{u};{Environment.NewLine}")),
			parseOptions,
			path: "GlobalUsings.g.cs");

		return CSharpCompilation.Create(
			"Xpandables.AsyncPaged",
			[.. sources, globalUsings],
			TrustedPlatformReferences(),
			new CSharpCompilationOptions(
				OutputKind.DynamicallyLinkedLibrary,
				nullableContextOptions: NullableContextOptions.Enable,
				checkOverflow: true));
	}

	/// <summary>
	/// System.AsyncPaged declares a <c>JsonSerializerContext</c>; without the System.Text.Json source generator its
	/// generated half is missing and the compilation cannot be error-free. The generator's path comes from the
	/// test project (MSBuild resolves it from the targeting pack).
	/// </summary>
	private static Compilation RunSystemTextJsonGenerator(Compilation compilation, CSharpParseOptions parseOptions)
	{
		var reference = new AnalyzerFileReference(Metadata("SystemTextJsonGeneratorPath"), new LoadFromAssemblyLoader());

		CSharpGeneratorDriver
			.Create([.. reference.GetGenerators(LanguageNames.CSharp)], parseOptions: parseOptions)
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);

		return output;
	}

	private static string Describe(IEnumerable<Diagnostic> diagnostics) =>
		string.Join(Environment.NewLine, diagnostics.Select(static d => $"{d.Id} {d.Location.GetLineSpan()}: {d.GetMessage(CultureInfo.InvariantCulture)}"));

	private sealed class LoadFromAssemblyLoader : IAnalyzerAssemblyLoader
	{
		public void AddDependencyLocation(string fullPath)
		{
		}

		public Assembly LoadFromPath(string fullPath) => Assembly.LoadFrom(fullPath);
	}
}
