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
	public void MissingOwnerAttribute_ReportsXPG003()
	{
		string paged = PagedStubs.Replace("OwnsPagedOperatorsAttribute", "SomethingElseAttribute", StringComparison.Ordinal);

		(GeneratorDriverRunResult result, _) = Run(paged, BclStubs);

		Diagnostic diagnostic = Assert.Single(result.Diagnostics);
		Assert.Equal("XPG003", diagnostic.Id);
		Assert.Contains("'System.Linq.OwnsPagedOperatorsAttribute' was not found", diagnostic.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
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
			+ "\t/// <remarks>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</remarks>\r\n"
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
				[OwnsPagedOperators("LeftJoin", "RightJoin")] public static partial class OuterJoinExtensions { }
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

		Assert.Equal(89, actual.Length);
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

	// ---- Drift test (spec 4.6) ------------------------------------------------------------------------------
	// Regeneration (Git Bash, repository root):
	//   XPANDABLES_REGENERATE=1 dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release \
	//     -p:GeneratePackageOnBuild=false -p:BuildProjectReferences=false \
	//     --filter "FullyQualifiedName~PagedOperatorGeneratorTests.GeneratedPagedOperators_MatchTheCommittedFiles"
	// BuildProjectReferences=false: this project references System.AsyncPaged through System.Handlers, and the
	// library does not compile while a hand-written overload is deleted and not yet regenerated. It reuses the
	// referenced assemblies of the last build; the test reads the System.AsyncPaged sources from disk.

	private const string RegenerateVariable = "XPANDABLES_REGENERATE";

	private static readonly string[] ImplicitUsings =
		["System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading", "System.Threading.Tasks"];

	/// <summary>
	/// Runs the generator over the System.AsyncPaged sources, without the committed <c>System.Linq/Generated</c>
	/// folder, and compares its output with the committed files (newline-normalized, same file set). With
	/// <c>XPANDABLES_REGENERATE=1</c> it rewrites them (CRLF, UTF-8 with BOM), deletes stale ones, and passes.
	/// </summary>
	[Fact]
	public void GeneratedPagedOperators_MatchTheCommittedFiles()
	{
		string sourceDir = Path.GetFullPath(Metadata("AsyncPagedSourceDir"));
		string generatedDir = Path.Combine(sourceDir, "System.Linq", "Generated");

		CSharpParseOptions parseOptions = new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.Diagnose)
			.WithPreprocessorSymbols("NET", "NET10_0", "NET10_0_OR_GREATER");

		Compilation input = RunSystemTextJsonGenerator(CreateInput(sourceDir, generatedDir, parseOptions), parseOptions);

		GeneratorDriver driver = CSharpGeneratorDriver
			.Create([new PagedOperatorGenerator().AsSourceGenerator()], parseOptions: parseOptions)
			.RunGeneratorsAndUpdateCompilation(input, out Compilation output, out ImmutableArray<Diagnostic> generatorDiagnostics);

		Assert.True(generatorDiagnostics.IsEmpty, "PagedOperatorGenerator reported:" + Environment.NewLine + Describe(generatorDiagnostics));

		GeneratorRunResult run = driver.GetRunResult().Results.Single();
		ImmutableArray<Diagnostic> problems = [.. output.GetDiagnostics().Where(d =>
			d.Severity == DiagnosticSeverity.Error
			|| (d.Severity == DiagnosticSeverity.Warning && d.Location.SourceTree is { } tree && run.GeneratedSources.Any(s => s.SyntaxTree == tree)))];
		Assert.True(problems.IsEmpty, "The generated operators do not compile with the hand-written sources:" + Environment.NewLine + Describe(problems));

		Dictionary<string, string> expected = run.GeneratedSources.ToDictionary(
			static s => s.HintName,
			static s => Normalize(s.SourceText.ToString()),
			StringComparer.Ordinal);

		// Guards against a vacuous pass (and a regeneration that deletes every file) when the source directory
		// resolves to a folder without the System.AsyncPaged sources.
		Assert.True(expected.Count > 0, $"PagedOperatorGenerator emitted nothing from '{sourceDir}'; check the AsyncPagedSourceDir metadata.");

		if (Environment.GetEnvironmentVariable(RegenerateVariable) == "1")
		{
			Regenerate(generatedDir, expected);
			return;
		}

		string[] committed = Directory.Exists(generatedDir)
			? [.. Directory.GetFiles(generatedDir, "*.g.cs").Select(static p => Path.GetFileName(p))]
			: [];

		Assert.True(
			expected.Keys.OrderBy(static k => k, StringComparer.Ordinal).SequenceEqual(committed.OrderBy(static k => k, StringComparer.Ordinal)),
			$"Generated files [{string.Join(", ", expected.Keys.OrderBy(static k => k, StringComparer.Ordinal))}] differ from committed files [{string.Join(", ", committed.OrderBy(static k => k, StringComparer.Ordinal))}]. Run the test with {RegenerateVariable}=1 and commit the result.");

		foreach ((string hintName, string text) in expected)
		{
			string actual = Normalize(File.ReadAllText(Path.Combine(generatedDir, hintName)));
			Assert.True(text == actual, $"{hintName} is out of date. Run the test with {RegenerateVariable}=1 and commit the result.");
		}
	}

	private static string Metadata(string key) =>
		typeof(PagedOperatorGeneratorTests).Assembly
			.GetCustomAttributes<AssemblyMetadataAttribute>()
			.Single(a => a.Key == key)
			.Value!;

	private static CSharpCompilation CreateInput(string sourceDir, string generatedDir, CSharpParseOptions parseOptions)
	{
		string[] excluded =
		[
			Path.Combine(sourceDir, "bin") + Path.DirectorySeparatorChar,
			Path.Combine(sourceDir, "obj") + Path.DirectorySeparatorChar,
			generatedDir + Path.DirectorySeparatorChar,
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

	private static void Regenerate(string generatedDir, Dictionary<string, string> expected)
	{
		Directory.CreateDirectory(generatedDir);

		foreach (string stale in Directory.GetFiles(generatedDir, "*.g.cs").Where(p => !expected.ContainsKey(Path.GetFileName(p))))
		{
			File.Delete(stale);
		}

		foreach ((string hintName, string text) in expected)
		{
			File.WriteAllText(Path.Combine(generatedDir, hintName), text.Replace("\n", "\r\n"), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
		}
	}

	private static string Normalize(string text) => text.Replace("\r\n", "\n");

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
