namespace System.Generators.Tests;

using System.Collections.Generic;
using System.Composition;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

public sealed class ServiceRegistrationGeneratorTests
{
	/// <summary>
	/// The System.Composition surface the generated registration binds to, declared in source so the test does not
	/// depend on the Xpandables.Net assembly. IServiceCollection and IConfiguration come from the real
	/// Microsoft.Extensions assemblies (see <see cref="GetReferences"/>).
	/// </summary>
	private const string ServiceStubs = """
		namespace System.Composition
		{
			public interface IAddService
			{
				void AddServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services);
				void AddServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services, Microsoft.Extensions.Configuration.IConfiguration configuration);
			}
		}
		""";

	private const string RegistrationHint = "Services.Registration.g.cs";

	[Fact]
	public void Concrete_Implementer_Should_Be_Instantiated_In_Both_Overloads()
	{
		const string source = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public sealed class OrderModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}

			internal sealed class AuditModule : IAddService
			{
				void IAddService.AddServices(IServiceCollection services) { }
				void IAddService.AddServices(IServiceCollection services, IConfiguration configuration) { }
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);
		string generated = GetSource(result, RegistrationHint);

		Assert.Contains("internal static class GeneratedServiceRegistrationExtensions", generated, StringComparison.Ordinal);
		Assert.Contains("((global::System.Composition.IAddService)new global::App.OrderModule()).AddServices(services, configuration);", generated, StringComparison.Ordinal);
		Assert.Contains("((global::System.Composition.IAddService)new global::App.OrderModule()).AddServices(services);", generated, StringComparison.Ordinal);
		Assert.Contains("((global::System.Composition.IAddService)new global::App.AuditModule()).AddServices(services);", generated, StringComparison.Ordinal);
		Assert.True(
			generated.IndexOf("global::App.AuditModule", StringComparison.Ordinal) < generated.IndexOf("global::App.OrderModule", StringComparison.Ordinal),
			"Types are emitted in ordinal order of their fully qualified names.");
		AssertCompiles(result, output);
	}

	[Fact]
	public void Abstract_Generic_And_Private_Nested_Types_Should_Be_Skipped()
	{
		const string source = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public abstract class BaseModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}

			public sealed class GenericModule<T> : BaseModule { }

			public sealed class Host
			{
				private sealed class HiddenModule : BaseModule { }
			}

			public sealed class RealModule : BaseModule { }
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);
		string generated = GetSource(result, RegistrationHint);

		Assert.Contains("new global::App.RealModule()", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("BaseModule", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("GenericModule", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("HiddenModule", generated, StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void Partial_Type_Should_Be_Registered_Once()
	{
		const string source = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public sealed partial class SplitModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
			}

			[System.Serializable]
			public sealed partial class SplitModule
			{
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);
		string generated = GetSource(result, RegistrationHint);

		Assert.Equal(1, CountOccurrences(generated, "new global::App.SplitModule()).AddServices(services);"));
		AssertCompiles(result, output);
	}

	// Review Focus 2: a public nested implementer is registered under its containing type's name.
	[Fact]
	public void Public_Nested_Type_Should_Be_Registered_With_Its_Containing_Type()
	{
		const string source = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public static class Outer
			{
				public sealed class InnerModule : IAddService
				{
					public void AddServices(IServiceCollection services) { }
					public void AddServices(IServiceCollection services, IConfiguration configuration) { }
				}
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);
		string generated = GetSource(result, RegistrationHint);

		Assert.Equal(1, CountOccurrences(generated, "new global::App.Outer.InnerModule()).AddServices(services);"));
		AssertCompiles(result, output);
	}

	[Fact]
	public void Constructor_With_Parameters_Should_Report_XSR001_And_Skip()
	{
		const string source = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public sealed class NeedsName(string name) : IAddService
			{
				public string Name { get; } = name;
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);

		Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Id == "XSR001");
		Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
		Assert.Contains("global::App.NeedsName", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.True(diagnostic.Location.IsInSource);
		Assert.DoesNotContain("NeedsName", GetSource(result, RegistrationHint), StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void No_Output_When_IAddService_Is_Absent()
	{
		const string source = """
			namespace App;

			public sealed class Plain : System.IDisposable
			{
				public void Dispose() { }
			}
			""";

		(GeneratorDriverRunResult result, _) = Run(source);

		Assert.Empty(result.GeneratedTrees);
		Assert.Empty(result.Diagnostics);
	}

	private static int CountOccurrences(string text, string value)
	{
		int count = 0;
		for (int index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
		{
			count++;
		}

		return count;
	}

	private static (GeneratorDriverRunResult Result, Compilation Output) Run(params string[] sources) =>
		Run(CreateCompilation("test", sources));

	private static (GeneratorDriverRunResult Result, Compilation Output) Run(Compilation compilation)
	{
		GeneratorDriver driver = CSharpGeneratorDriver.Create(new ServiceRegistrationGenerator())
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);

		return (driver.GetRunResult(), output);
	}

	private static CSharpCompilation CreateCompilation(string assemblyName, string[] sources, params MetadataReference[] references) =>
		CSharpCompilation.Create(
			assemblyName,
			sources.Select(static s => CSharpSyntaxTree.ParseText(s)),
			[.. GetReferences(), .. references],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

	private static string GetSource(GeneratorDriverRunResult result, string hintName) =>
		result.Results
			.SelectMany(r => r.GeneratedSources)
			.Single(s => s.HintName == hintName)
			.SourceText
			.ToString();

	/// <summary>
	/// The output compilation has no errors anywhere and the generated files raise no warnings, so the generated
	/// code survives a consumer built with nullable enabled and warnings as errors.
	/// </summary>
	private static void AssertCompiles(GeneratorDriverRunResult result, Compilation output)
	{
		List<Diagnostic> problems = [.. output.GetDiagnostics().Where(d =>
			d.Severity == DiagnosticSeverity.Error
			|| (d.Severity == DiagnosticSeverity.Warning && d.Location.SourceTree is { } tree && result.GeneratedTrees.Contains(tree)))];

		Assert.Empty(problems);
	}

	private static MetadataReference[] GetReferences()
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
		Add(typeof(Enumerable).Assembly.Location);
		Add(typeof(IServiceCollection).Assembly.Location);
		Add(typeof(IConfiguration).Assembly.Location);
		foreach (string name in new[] { "netstandard", "System.Runtime", "System.ComponentModel", "System.ComponentModel.Primitives" })
		{
			try
			{
				Add(Assembly.Load(name).Location);
			}
			catch
			{
			}
		}

		return [.. refs];
	}
}
