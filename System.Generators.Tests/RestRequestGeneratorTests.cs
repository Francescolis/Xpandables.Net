using System.Reflection;
using System.Rests;
using System.Runtime.Loader;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.Extensions.DependencyInjection;

namespace System.Generators.Tests;

/// <summary>
/// The partial implementations the RestRequestGenerator completes REST requests with (System.Rests R1): each request is
/// compiled, loaded and asked for its attribute and its deserializer, as the runtime does.
/// </summary>
public sealed partial class RestRequestGeneratorTests
{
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
			public sealed partial class Item : IRestRequest;
			""", "App");

		RestAttribute built = Build(run, "App.Item");

		Assert.Equal(type, built.GetType().Name);
		Assert.Equal("/items/{id}", built.Path);
		Assert.True(built.IsSecured);
		Assert.Equal("Basic", built.Scheme);
		Assert.Equal(RestSettings.Location.Query | RestSettings.Location.Path, built.Location);
	}

	[Fact]
	public void AbstractBase_ImplementsTheBuilder_TheDerivedRequestInheritsIt()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			[RestGet("/base")]
			public abstract partial class Base : IRestRequest;
			public sealed class Derived : Base;
			""", "App");

		Assert.Equal("/base", Build(run, "App.Derived").Path);
		Assert.DoesNotContain("class Derived", run.Generated, StringComparison.Ordinal);
	}

	[Fact]
	public void ConcreteBase_ImplementsTheBuilder_TheDerivedRequestInheritsIt()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			[RestGet("/base")]
			public partial class Base : IRestRequest;
			public sealed class Derived : Base;
			""", "App");

		Assert.Equal("/base", Build(run, "App.Derived").Path);
	}

	[Fact]
	public void DerivedAttribute_WinsOverTheBase()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			[RestGet("/base")]
			public abstract partial class Base : IRestRequest;
			[RestPost("/derived")]
			public sealed partial class Derived : Base;
			""", "App");

		RestAttribute built = Build(run, "App.Derived");

		Assert.IsType<RestPostAttribute>(built);
		Assert.Equal("/derived", built.Path);
	}

	[Fact]
	public void BaseOfAReferencedAssembly_ItsBuilderIsInherited()
	{
		GeneratorRun library = Run("""
			using System.Rests;
			namespace Lib;
			[RestPost("/lib", IsSecured = true)]
			public abstract partial class LibBase : IRestRequest;
			""", "Lib");

		GeneratorRun run = Run("""
			namespace App;
			public sealed class FromLib : Lib.LibBase;
			""", "App", library.Reference);

		RestAttribute built = Build(run, "App.FromLib", library);

		Assert.Equal("/lib", built.Path);
		Assert.True(built.IsSecured);
		Assert.Empty(run.Sources);
	}

	[Fact]
	public void BaseOfAnAssemblyCompiledWithoutTheGenerator_IsRebuiltOnTheRequest()
	{
		GeneratorRun library = Compile("""
			using System.Rests;
			namespace Lib;
			[RestPost("/old")]
			public abstract class OldBase : IRestRequest;
			""", "Lib");

		GeneratorRun run = Run("""
			namespace App;
			public sealed partial class FromOld : Lib.OldBase;
			""", "App", library.Reference);

		Assert.Equal("/old", Build(run, "App.FromOld", library).Path);
	}

	[Fact]
	public void HandWrittenBuilder_KeepsPriority_NothingIsGenerated()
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

		Assert.Equal("/built", Build(run, "App.Built").Path);
		Assert.Empty(run.Sources);
	}

	[Fact]
	public void StreamAndPagedRequests_GetTheirDeserializers()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			public sealed record Row(int Id);
			[RestGet("/rows")]
			public sealed partial class Rows : IRestRequestStream<Row>;
			[RestGet("/pages")]
			public sealed partial class Pages : IRestRequestStreamPaged<Row>;
			""", "App");

		Assembly assembly = Load(run);
		Type row = assembly.GetType("App.Row", throwOnError: true)!;
		Assert.IsAssignableFrom(typeof(IRestStreamDeserializer<>).MakeGenericType(row), Activator.CreateInstance(assembly.GetType("App.Rows")!));
		Assert.IsAssignableFrom(typeof(IRestStreamPagedDeserializer<>).MakeGenericType(row), Activator.CreateInstance(assembly.GetType("App.Pages")!));
		Assert.Equal("/pages", Build(run, "App.Pages").Path);
	}

	[Fact]
	public void HandWrittenBuilderOnAStream_GetsItsDeserializerOnly()
	{
		GeneratorRun run = Run("""
			using System;
			using System.Rests;
			namespace App;
			public sealed record Row(int Id);
			public sealed partial class BuiltStream : IRestRequestStream<Row>, IRestAttributeBuilder
			{
				public RestAttribute Build(IServiceProvider serviceProvider) => new RestGetAttribute("/rows");
			}
			""", "App");

		Assert.IsAssignableFrom<IRestStreamDeserializer>(Create(run, "App.BuiltStream"));
		Assert.Equal("/rows", Build(run, "App.BuiltStream").Path);
		Assert.DoesNotContain("IRestAttributeBuilder", run.Generated, StringComparison.Ordinal);
	}

	[Fact]
	public void HandWrittenDeserializer_IsKept()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			public sealed record Row(int Id);
			public sealed class Custom : IRestRequestStream<Row>, IRestStreamDeserializer<Row>, IRestAttributeBuilder
			{
				public RestAttribute Build(System.IServiceProvider serviceProvider) => new RestGetAttribute("/custom");
			}
			""", "App");

		Assert.Empty(run.Errors);
		Assert.Empty(run.Sources);
	}

	[Fact]
	public void GenericStreamRequest_IsCompleted()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			public sealed record Row(int Id);
			[RestGet("/page")]
			public sealed partial class Page<T> : IRestRequestStream<T> where T : notnull;
			""", "App");

		Assembly assembly = Load(run);
		Type row = assembly.GetType("App.Row", throwOnError: true)!;
		object page = Activator.CreateInstance(assembly.GetType("App.Page`1", throwOnError: true)!.MakeGenericType(row))!;

		Assert.IsAssignableFrom(typeof(IRestStreamDeserializer<>).MakeGenericType(row), page);
		Assert.Equal("/page", ((IRestAttributeBuilder)page).Build(Services).Path);
	}

	[Fact]
	public void RequestsNestedInAGenericType_AreCompleted()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			public partial class Api<T> where T : notnull
			{
				[RestGet("/x")]
				public sealed partial class Get : IRestRequest;

				[RestGet("/s")]
				public sealed partial class Stream : IRestRequestStream<T>;
			}
			""", "App");

		Assembly assembly = Load(run);
		object get = Activator.CreateInstance(assembly.GetType("App.Api`1+Get", throwOnError: true)!.MakeGenericType(typeof(int)))!;
		object stream = Activator.CreateInstance(assembly.GetType("App.Api`1+Stream", throwOnError: true)!.MakeGenericType(typeof(string)))!;

		Assert.Equal("/x", ((IRestAttributeBuilder)get).Build(Services).Path);
		Assert.IsAssignableFrom(typeof(IRestStreamDeserializer<>).MakeGenericType(typeof(string)), stream);
	}

	[Fact]
	public void StructRequest_IsCompleted()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			[RestDelete("/items")]
			public readonly partial record struct Remove(int Id) : IRestRequest;
			""", "App");

		Assert.IsType<RestDeleteAttribute>(Build(run, "App.Remove"));
	}

	[Fact] // generated inside the request, private types are reachable
	public void PrivateRequestWithAPrivateAttribute_IsCompleted()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			public static partial class Holder
			{
				private sealed class SecretAttribute : RestAttribute
				{
					public SecretAttribute() => Path = "/secret";
				}

				private sealed record Row(int Id);

				[Secret]
				private sealed partial class Hidden : IRestRequestStream<Row>;
			}
			""", "App");

		Assert.Equal("/secret", Build(run, "App.Holder+Hidden").Path);
		Assert.IsAssignableFrom<IRestStreamDeserializer>(Create(run, "App.Holder+Hidden"));
	}

	[Fact] // an internal attribute of the assembly declaring the base request
	public void InternalAttributeOfAnotherAssembly_Xrr001()
	{
		GeneratorRun library = Compile("""
			using System.Rests;
			namespace Lib;
			internal sealed class MyGetAttribute : RestAttribute;
			[MyGet]
			public abstract class LibBase : IRestRequest;
			""", "Lib");

		GeneratorRun run = Run("""
			namespace App;
			public sealed partial class FromLib : Lib.LibBase;
			""", "App", library.Reference);

		Assert.Equal("XRR001", Assert.Single(run.Errors).Id);
		Assert.Empty(run.Sources);
	}

	[Fact] // a public attribute whose constructor is internal to its assembly
	public void AttributeWithAnInternalConstructorOfAnotherAssembly_Xrr001()
	{
		GeneratorRun library = Compile("""
			using System.Rests;
			namespace Lib;
			public sealed class OddAttribute : RestAttribute
			{
				internal OddAttribute() { }
			}
			public static class Holder
			{
				[Odd]
				public abstract class LibBase : IRestRequest;
			}
			""", "Lib");

		GeneratorRun run = Run("""
			namespace App;
			public sealed partial class FromLib : Lib.Holder.LibBase;
			""", "App", library.Reference);

		Assert.Equal("XRR001", Assert.Single(run.Errors).Id);
	}

	[Fact] // a generated partial cannot extend a file-local type
	public void FileLocalRequest_Xrr002()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			[RestGet("/health")]
			file sealed partial class Health : IRestRequest;
			""", "App");

		Assert.Equal("XRR002", Assert.Single(run.Errors).Id);
		Assert.Empty(run.Sources);
	}

	[Fact]
	public void TwoRestAttributesOnARequest_Xrr004()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			[RestGet("/a")]
			[RestPost("/b")]
			public sealed partial class Twice : IRestRequest;
			""", "App");

		Assert.Equal("XRR004", Assert.Single(run.Errors).Id);
		Assert.Empty(run.Sources);
	}

	[Fact]
	public void RequestNotPartial_GeneratesNothing()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			[RestGet("/x")]
			public sealed class Plain : IRestRequest;
			public static class Outer
			{
				[RestGet("/y")]
				public sealed partial class Nested : IRestRequest;
			}
			""", "App");

		Assert.Empty(run.Errors);
		Assert.Empty(run.Sources);
	}

	[Fact] // literals of every kind compile
	public void Literals_OfEveryKind_Compile()
	{
		GeneratorRun run = Run("""
			using System;
			using System.Rests;
			namespace App;
			[Flags] public enum Marks { None = 0, A = 1, B = 2, Minus = -8 }
			public sealed class RichAttribute : RestAttribute
			{
				public RichAttribute(string path, string? note = null) => Path = path;
				public float Weight { get; set; }
				public double Ratio { get; set; }
				public char Letter { get; set; }
				public long Big { get; set; }
				public Marks Marks { get; set; }
				public Type? Kind { get; set; }
				public string[]? Tags { get; set; }
				public int[]? Missing { get; set; }
				public string? @event { get; set; }
			}
			public static class Nest { public sealed class Inner<T>; }
			[Rich("a \"quoted\\ path\"", Weight = float.NaN, Ratio = 0.1, Letter = '\'', Big = -9000000000,
				Marks = Marks.A | Marks.Minus, Kind = typeof(Nest.Inner<int>), Tags = new[] { "x", null! }, Missing = null, @event = "e")]
			public sealed partial class Rich : IRestRequest;
			""", "App");

		RestAttribute built = Build(run, "App.Rich");

		Assert.Equal("a \"quoted\\ path\"", built.Path);
		Assert.True(float.IsNaN((float)built.GetType().GetProperty("Weight")!.GetValue(built)!));
		Assert.Equal(0.1, (double)built.GetType().GetProperty("Ratio")!.GetValue(built)!);
		Assert.Equal(-9000000000L, (long)built.GetType().GetProperty("Big")!.GetValue(built)!);
		Assert.Equal(-7, Convert.ToInt32(built.GetType().GetProperty("Marks")!.GetValue(built)!, Globalization.CultureInfo.InvariantCulture));
		Assert.Equal("e", built.GetType().GetProperty("event")!.GetValue(built));
	}

	[Fact]
	public void Literals_RoundTripExactly()
	{
		GeneratorRun run = Run("""
			using System;
			using System.Rests;
			namespace App;
			public enum Sign : long { Low = long.MinValue, High = long.MaxValue }
			public sealed class ExactAttribute : RestAttribute
			{
				public ExactAttribute(string path) => Path = path;
				public float Single { get; set; }
				public float SingleNaN { get; set; }
				public float SingleInfinity { get; set; }
				public double Double { get; set; }
				public double DoubleNegativeZero { get; set; }
				public double DoubleNegativeInfinity { get; set; }
				public double DoubleEpsilon { get; set; }
				public long Long { get; set; }
				public ulong ULong { get; set; }
				public sbyte SByte { get; set; }
				public char Quote { get; set; }
				public char Nul { get; set; }
				public Sign Sign { get; set; }
				public object? Boxed { get; set; }
			}
			[Exact("say \"hi\"\\\r\n😀", Single = 0.1f, SingleNaN = float.NaN, SingleInfinity = float.PositiveInfinity,
				Double = 1.0 / 3, DoubleNegativeZero = -0.0, DoubleNegativeInfinity = double.NegativeInfinity, DoubleEpsilon = double.Epsilon,
				Long = long.MinValue, ULong = ulong.MaxValue, SByte = sbyte.MinValue, Quote = '\'', Nul = '\0', Sign = Sign.Low, Boxed = 2.5f)]
			public sealed partial class Exact : IRestRequest;
			""", "App");

		RestAttribute built = Build(run, "App.Exact");
		object? Value(string name) => built.GetType().GetProperty(name)!.GetValue(built);

		Assert.Equal("say \"hi\"\\\r\n😀", built.Path);
		Assert.Equal(BitConverter.SingleToInt32Bits(0.1f), BitConverter.SingleToInt32Bits((float)Value("Single")!));
		Assert.True(float.IsNaN((float)Value("SingleNaN")!));
		Assert.Equal(float.PositiveInfinity, (float)Value("SingleInfinity")!);
		Assert.Equal(BitConverter.DoubleToInt64Bits(1.0 / 3), BitConverter.DoubleToInt64Bits((double)Value("Double")!));
		Assert.Equal(BitConverter.DoubleToInt64Bits(-0.0), BitConverter.DoubleToInt64Bits((double)Value("DoubleNegativeZero")!));
		Assert.Equal(double.NegativeInfinity, (double)Value("DoubleNegativeInfinity")!);
		Assert.Equal(double.Epsilon, (double)Value("DoubleEpsilon")!);
		Assert.Equal(long.MinValue, (long)Value("Long")!);
		Assert.Equal(ulong.MaxValue, (ulong)Value("ULong")!);
		Assert.Equal(sbyte.MinValue, (sbyte)Value("SByte")!);
		Assert.Equal('\'', (char)Value("Quote")!);
		Assert.Equal('\0', (char)Value("Nul")!);
		Assert.Equal(long.MinValue, Convert.ToInt64(Value("Sign"), Globalization.CultureInfo.InvariantCulture));
		Assert.Equal(2.5f, Assert.IsType<float>(Value("Boxed")));
	}

	[Fact] // a partial whose base list is on its second declaration; the global namespace; a nested request
	public void PartialGlobalAndNestedRequests_AreCompleted()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			[RestGet("/global")]
			public sealed partial class GlobalRequest;
			public sealed partial class GlobalRequest : IRestRequest;
			namespace App
			{
				public static partial class Outer
				{
					[RestGet("/nested")]
					public sealed partial class Nested : IRestRequest;
				}
			}
			""", "App");

		Assert.Equal("/global", Build(run, "GlobalRequest").Path);
		Assert.Equal("/nested", Build(run, "App.Outer+Nested").Path);
	}

	[Fact] // an unrelated edit leaves the step cached
	public void UnrelatedEdit_IsCached()
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			"App",
			[CSharpSyntaxTree.ParseText("""
				using System.Rests;
				namespace App;
				[RestGet("/x")]
				public sealed partial class Get : IRestRequest;
				""")],
			GetReferences(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
		GeneratorDriver driver = CSharpGeneratorDriver.Create(
			[new RestRequestGenerator().AsSourceGenerator()],
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
		driver = driver.RunGenerators(compilation);

		CSharpCompilation edited = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("namespace Other; public sealed class Unrelated { }"));
		GeneratorRunResult result = driver.RunGenerators(edited).GetRunResult().Results[0];

		IncrementalGeneratorRunStep[] steps = [.. result.TrackedSteps["RestRequestTypes"], .. result.TrackedOutputSteps.SelectMany(step => step.Value)];
		Assert.NotEmpty(steps);
		Assert.All(
			steps.SelectMany(step => step.Outputs),
			output => Assert.True(
				output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
				$"step output was {output.Reason}"));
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

	[Fact] // the generated builder returns one immutable instance; init-only named arguments bind
	public void GeneratedBuild_ReturnsOneInstance_WithItsNamedArguments()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			[RestGet("/x", IsSecured = true, Accept = "text/plain", Scheme = "Basic")]
			public sealed partial class Cached : IRestRequest;
			""", "App");

		// One load: two loads would give two distinct types (R1).
		var request = Assert.IsAssignableFrom<IRestAttributeBuilder>(Create(run, "App.Cached"));
		RestAttribute first = request.Build(Services);
		RestAttribute second = request.Build(Services);

		Assert.Same(first, second);
		Assert.True(first.IsSecured);
		Assert.Equal("text/plain", first.Accept);
		Assert.Equal("Basic", first.Scheme);
	}

	private static readonly IServiceProvider Services = new ServiceCollection().BuildServiceProvider();

	private static RestAttribute Build(GeneratorRun run, string typeName, params GeneratorRun[] references) =>
		Assert.IsAssignableFrom<IRestAttributeBuilder>(Create(run, typeName, references)).Build(Services);

	private static object Create(GeneratorRun run, string typeName, params GeneratorRun[] references) =>
		Activator.CreateInstance(Load(run, references).GetType(typeName, throwOnError: true)!, nonPublic: true)!;

	/// <summary>Emits the run (and the runs it references) and loads them into a context of their own.</summary>
	private static Assembly Load(GeneratorRun run, params GeneratorRun[] references)
	{
		var context = new InMemoryContext();
		foreach (GeneratorRun reference in references)
		{
			_ = context.Add(reference.Compilation);
		}

		return context.Add(run.Compilation);
	}

	private sealed class InMemoryContext() : AssemblyLoadContext(isCollectible: true)
	{
		private readonly Dictionary<string, Assembly> _assemblies = new(StringComparer.Ordinal);

		public Assembly Add(Compilation compilation)
		{
			using var stream = new MemoryStream();
			EmitResult result = compilation.Emit(stream);
			Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
			stream.Position = 0;
			Assembly assembly = LoadFromStream(stream);
			_assemblies[compilation.AssemblyName!] = assembly;
			return assembly;
		}

		protected override Assembly? Load(AssemblyName assemblyName) =>
			_assemblies.GetValueOrDefault(assemblyName.Name!);
	}

	private sealed record GeneratorRun(Compilation Compilation, GeneratorDriverRunResult? Result)
	{
		public IReadOnlyList<GeneratedSourceResult> Sources => Result?.Results[0].GeneratedSources ?? [];

		public string Generated => string.Join(Environment.NewLine, Sources.Select(source => source.SourceText.ToString()));

		public IReadOnlyList<Diagnostic> Diagnostics =>
			[.. Result?.Diagnostics ?? [], .. Compilation.GetDiagnostics()];

		public IReadOnlyList<Diagnostic> Errors =>
			[.. Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)];

		public IReadOnlyList<Diagnostic> Warnings =>
			[.. Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning)];

		public MetadataReference Reference => Compilation.ToMetadataReference();
	}

	private static CSharpCompilation Create(string source, string assemblyName, MetadataReference[] references) =>
		CSharpCompilation.Create(
			assemblyName,
			[CSharpSyntaxTree.ParseText(source, path: assemblyName + ".cs")],
			[.. GetReferences(), .. references],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

	/// <summary>Compiles <paramref name="source"/> with the generator.</summary>
	private static GeneratorRun Run(string source, string assemblyName, params MetadataReference[] references)
	{
		GeneratorDriver driver = CSharpGeneratorDriver.Create(new RestRequestGenerator())
			.RunGeneratorsAndUpdateCompilation(Create(source, assemblyName, references), out Compilation output, out _);
		return new GeneratorRun(output, driver.GetRunResult());
	}

	/// <summary>Compiles <paramref name="source"/> as an assembly built without the generator would be.</summary>
	private static GeneratorRun Compile(string source, string assemblyName, params MetadataReference[] references) =>
		new(Create(source, assemblyName, references), null);

	internal static MetadataReference[] GetReferences()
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
