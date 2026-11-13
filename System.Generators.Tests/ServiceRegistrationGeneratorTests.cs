namespace System.Generators.Tests;

using System.Collections.Generic;
using System.Composition;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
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

	/// <summary>
	/// The ASP.NET Core surface the generated pipeline binds to. The test project does not reference ASP.NET Core,
	/// and the generator only needs the names to match.
	/// </summary>
	private const string PipelineStubs = """
		namespace Microsoft.AspNetCore.Builder
		{
			public sealed class WebApplication { }

			public interface IUseService
			{
				int Order { get; }
				void UseServices(WebApplication application);
				System.Threading.Tasks.Task UseServicesAsync(WebApplication application, System.Threading.CancellationToken cancellationToken = default);
			}
		}
		""";

	/// <summary>The System.Net cache-type surface the generated resolver registration binds to.</summary>
	private const string CacheStubs = """
		namespace System
		{
			[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
			public sealed class CacheTypeAttribute(string? name = null) : Attribute
			{
				public string? Name { get; } = name;
			}

			public interface ICacheTypeResolver { }

			public sealed class CacheTypeResolver(System.Collections.Generic.IReadOnlyDictionary<string, Type> types) : ICacheTypeResolver
			{
				public int Count => types.Count;
			}

			public sealed class CacheTypeRegistration(string source, System.Collections.Generic.IReadOnlyDictionary<string, Type> types)
			{
				public string Source { get; } = source;
				public System.Collections.Generic.IReadOnlyDictionary<string, Type> Types { get; } = types;
			}
		}

		namespace Microsoft.Extensions.DependencyInjection
		{
			public static class NetServiceCollectionExtensions
			{
				public static IServiceCollection AddXCacheTypes(this IServiceCollection services, System.CacheTypeRegistration registration) => services;
			}
		}
		""";

	/// <summary>The System.Events surface: events are cache types too, and the registry of their names and versions.</summary>
	private const string EventStubs = """
		namespace System.Events
		{
			public interface IEvent { }

			[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
			public sealed class EventNameAttribute(string name) : Attribute
			{
				public string Name { get; } = name;

				public int Version { get; set; } = 1;
			}

			[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = true)]
			public sealed class EventNameAliasAttribute(string name) : Attribute
			{
				public string Name { get; } = name;
			}

			public sealed record EventTypeInfo(Type Type, string Name, int Version, System.Collections.Generic.IReadOnlyList<string> Aliases);

			public sealed class EventTypeRegistry(System.Collections.Generic.IEnumerable<EventTypeInfo> types)
			{
				public System.Collections.Generic.IEnumerable<EventTypeInfo> Types { get; } = types;
			}

			public sealed class EventTypeRegistration(string source, System.Collections.Generic.IReadOnlyList<EventTypeInfo> types)
			{
				public string Source { get; } = source;
				public System.Collections.Generic.IReadOnlyList<EventTypeInfo> Types { get; } = types;
			}
		}

		namespace Microsoft.Extensions.DependencyInjection
		{
			public static class IEventExtensions
			{
				public static IServiceCollection AddXEventTypes(this IServiceCollection services, System.Events.EventTypeRegistration registration) => services;
			}
		}
		""";

	/// <summary>The AspNetCore.Net route contract the generated registration binds to.</summary>
	private const string RouteStubs = """
		namespace Microsoft.AspNetCore.Routing
		{
			public interface IEndpointRouteBuilder { }

			public interface IMinimalEndpointRoute
			{
				void AddRoutes(IEndpointRouteBuilder app);
			}
		}
		""";

	private const string EndpointRoutesHint = "Services.EndpointRoutes.g.cs";
	private const string RegistrationHint = "Services.Registration.g.cs";
	private const string PipelineHint = "Services.Pipeline.g.cs";
	private const string CacheTypesHint = "Services.CacheTypes.g.cs";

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

	// A public nested implementer is registered under its containing type's name.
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
		// A #pragma warning disable suppresses a generator warning only when its location is in a syntax tree of the compilation.
		Assert.Contains(diagnostic.Location.SourceTree, output.SyntaxTrees);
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

	// Diagnostic does not compare message arguments by value: XSR001 is reported once per type, not once per
	// partial-type part.
	[Fact]
	public void Partial_Type_Without_Parameterless_Constructor_Should_Report_XSR001_Once()
	{
		const string source = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public sealed partial class PartialCtorModule(int value) : IAddService
			{
				public int Value => value;
				public void AddServices(IServiceCollection services) { }
			}

			[System.Serializable]
			public sealed partial class PartialCtorModule
			{
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);

		Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Id == "XSR001");
		Assert.Contains("global::App.PartialCtorModule", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.DoesNotContain("PartialCtorModule", GetSource(result, RegistrationHint), StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	// A file-local type is invisible outside its declaring file: `new global::App.FileModule()` in the generated file
	// would be CS0234. It is skipped silently (it is not a "no accessible constructor" case).
	[Fact]
	public void File_Local_Implementer_Should_Be_Skipped()
	{
		const string source = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			file sealed class FileModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);
		string generated = GetSource(result, RegistrationHint);

		Assert.DoesNotContain("FileModule", generated, StringComparison.Ordinal);
		Assert.Empty(result.Diagnostics);
		AssertCompiles(result, output);
	}

	// `new T()` on a type with an unset required member is CS9035 unless the constructor carries
	// [SetsRequiredMembers]. The implicit parameterless constructor here does not, so it must report XSR001.
	[Fact]
	public void Required_Member_Without_SetsRequiredMembers_Should_Report_XSR001_And_Skip()
	{
		const string source = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public sealed class NeedsRequiredName : IAddService
			{
				public required string Name { get; init; }
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);

		Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Id == "XSR001");
		Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
		Assert.Contains("global::App.NeedsRequiredName", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.DoesNotContain("NeedsRequiredName", GetSource(result, RegistrationHint), StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	// [Obsolete] on the parameterless constructor makes `new T()` fail to compile (error obsoletion)
	// or breaks a warnings-as-errors consumer build (warning obsoletion); either way it must report XSR001.
	[Fact]
	public void Obsolete_Parameterless_Constructor_Should_Report_XSR001_And_Skip()
	{
		const string source = """
			using System;
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public sealed class LegacyModule : IAddService
			{
				[Obsolete("Use the DI-friendly constructor instead.")]
				public LegacyModule() { }

				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);

		Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Id == "XSR001");
		Assert.Contains("global::App.LegacyModule", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.DoesNotContain("LegacyModule", GetSource(result, RegistrationHint), StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	// Only a top-level type can be declared `file`, so a type nested inside one reports
	// IsFileLocal = false and IsSymbolAccessibleWithin = true for itself, even though it is just as invisible
	// outside the declaring file (CS0234) as its file-local container.
	[Fact]
	public void Type_Nested_In_File_Local_Type_Should_Be_Skipped()
	{
		const string source = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			file sealed class Outer
			{
				public sealed class Inner : IAddService
				{
					public void AddServices(IServiceCollection services) { }
					public void AddServices(IServiceCollection services, IConfiguration configuration) { }
				}
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);
		string generated = GetSource(result, RegistrationHint);

		Assert.DoesNotContain("Inner", generated, StringComparison.Ordinal);
		Assert.Empty(result.Diagnostics);
		AssertCompiles(result, output);
	}

	// [SetsRequiredMembers] is System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute: a correctly-annotated type
	// is registered. The positive counterpart of Required_Member_Without_SetsRequiredMembers_Should_Report_XSR001_And_Skip.
	[Fact]
	public void Required_Member_With_SetsRequiredMembers_Should_Be_Registered()
	{
		const string source = """
			using System.Composition;
			using System.Diagnostics.CodeAnalysis;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public sealed class ConfiguredModule : IAddService
			{
				public required string Name { get; init; }

				[SetsRequiredMembers]
				public ConfiguredModule() => Name = "default";

				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);
		string generated = GetSource(result, RegistrationHint);

		Assert.Contains("new global::App.ConfiguredModule()).AddServices(services);", generated, StringComparison.Ordinal);
		Assert.Empty(result.Diagnostics);
		AssertCompiles(result, output);
	}

	private const string AddServiceBody = """
				public void AddServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services) { }
				public void AddServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services, Microsoft.Extensions.Configuration.IConfiguration configuration) { }
		""";

	[Fact]
	public void ExcludedModule_IsNotInstantiated()
	{
		const string source = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public sealed class ExcludeFromRegistrationAttribute : System.Attribute;

			public sealed class OrderModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}

			[ExcludeFromRegistration]
			public sealed class HiddenModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);
		string generated = GetSource(result, RegistrationHint);

		Assert.Contains("global::App.OrderModule", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("global::App.HiddenModule", generated, StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	private static string[] Instantiated(string generated) =>
		[.. System.Text.RegularExpressions.Regex.Matches(generated, @"new (global::[\w.]+)\(\)")
			.Select(static m => m.Groups[1].Value)
			.Distinct()
			.OrderBy(static n => n, StringComparer.Ordinal)];

	[Fact] // the generated files end their lines with CRLF, whatever the raw literals and AppendLine write
	public void Generated_Files_Use_Crlf_Line_Endings_Only()
	{
		string source = """
			using System;
			using System.Composition;
			using System.Threading;
			using System.Threading.Tasks;
			using Microsoft.AspNetCore.Builder;

			namespace App;

			[CacheType("module")]
			public sealed class Module : IAddService, IUseService
			{
				public int Order => 0;
				public void UseServices(WebApplication application) { }
				public Task UseServicesAsync(WebApplication application, CancellationToken cancellationToken = default) => Task.CompletedTask;
			""" + AddServiceBody + """
			}
			""";

		const string route = """
			namespace App;

			public sealed class Route : Microsoft.AspNetCore.Routing.IMinimalEndpointRoute
			{
				public void AddRoutes(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder app) { }
			}
			""";

		(GeneratorDriverRunResult result, _) = Run(ServiceStubs, PipelineStubs, CacheStubs, RouteStubs, source, route);

		GeneratedSourceResult[] sources = [.. result.Results.SelectMany(static r => r.GeneratedSources)];
		Assert.Equal(4, sources.Length);
		Assert.All(sources, s => Assert.DoesNotMatch(@"(?<!\r)\n", s.SourceText.ToString()));
	}

	[Fact] // CRLF in the files of the other type shapes
	public void Struct_And_Record_Are_Registered_Protected_Constructor_And_Nested_In_Generic_Report()
	{
		string source = """
			using System.Composition;

			namespace App;

			public struct StructModule : IAddService
			{
			""" + AddServiceBody + """
			}

			public sealed record RecordModule : IAddService
			{
			""" + AddServiceBody + """
			}

			public class ProtectedModule : IAddService
			{
				protected ProtectedModule() { }
			""" + AddServiceBody + """
			}

			public sealed class Outer<T>
			{
				public sealed class NestedModule : IAddService
				{
			""" + AddServiceBody + """
				}
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);

		Assert.Equal(["global::App.RecordModule", "global::App.StructModule"], Instantiated(GetSource(result, RegistrationHint)));
		Diagnostic[] diagnostics = [.. result.Diagnostics.OrderBy(static d => d.GetMessage(), StringComparer.Ordinal)];
		Assert.Equal(2, diagnostics.Length);
		Assert.All(diagnostics, static d => Assert.Equal("XSR001", d.Id));
		Assert.Contains("global::App.Outer<T>.NestedModule", diagnostics[0].GetMessage(), StringComparison.Ordinal);
		Assert.Contains("generic type", diagnostics[0].GetMessage(), StringComparison.Ordinal);
		Assert.Contains("global::App.ProtectedModule", diagnostics[1].GetMessage(), StringComparison.Ordinal);
		Assert.Contains("parameterless constructor", diagnostics[1].GetMessage(), StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact] // an [Obsolete] type is reported as obsolete, not as having no parameterless constructor
	public void Obsolete_Containing_Type_Or_Warning_Form_Reports_XSR001_Naming_Obsolete()
	{
		string source = """
			using System;
			using System.Composition;

			namespace App;

			[Obsolete("Old.")]
			public static class Legacy
			{
				public sealed class InnerModule : IAddService
				{
			""" + AddServiceBody + """
				}
			}

			[Obsolete("Old.")]
			public sealed class WarnModule : IAddService
			{
			""" + AddServiceBody + """
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);

		Diagnostic[] diagnostics = [.. result.Diagnostics.OrderBy(static d => d.GetMessage(), StringComparer.Ordinal)];
		Assert.Equal(2, diagnostics.Length);
		Assert.All(diagnostics, d =>
		{
			Assert.Equal("XSR001", d.Id);
			Assert.Contains("[Obsolete]", d.GetMessage(), StringComparison.Ordinal);
			Assert.DoesNotContain("parameterless constructor", d.GetMessage(), StringComparison.Ordinal);
		});
		Assert.Empty(Instantiated(GetSource(result, RegistrationHint)));
		AssertCompiles(result, output);
	}

	[Fact] // an [Experimental] service is registered and its id suppressed, as for cache types
	public void Experimental_Service_Is_Registered_With_Its_Id_Suppressed()
	{
		string source = """
			using System.Composition;
			using System.Diagnostics.CodeAnalysis;

			namespace App;

			[Experimental("XPEXP02")]
			public sealed class PreviewModule : IAddService
			{
			""" + AddServiceBody + """
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);

		Assert.Empty(result.Diagnostics);
		Assert.Equal(["global::App.PreviewModule"], Instantiated(GetSource(result, RegistrationHint)));
		AssertCompiles(result, output);
	}

	[Fact] // each file instantiates its own kind only
	public void Registration_And_Pipeline_Instantiate_Exactly_Their_Own_Kind()
	{
		string source = """
			using System.Composition;
			using System.Threading;
			using System.Threading.Tasks;
			using Microsoft.AspNetCore.Builder;

			namespace App;

			public sealed class AddOnly : IAddService
			{
			""" + AddServiceBody + """
			}

			public sealed class UseOnly : IUseService
			{
				public int Order => 0;
				public void UseServices(WebApplication application) { }
				public Task UseServicesAsync(WebApplication application, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, PipelineStubs, source);

		Assert.Equal(["global::App.AddOnly"], Instantiated(GetSource(result, RegistrationHint)));
		Assert.Equal(["global::App.UseOnly"], Instantiated(GetSource(result, PipelineHint)));
		AssertCompiles(result, output);
	}

	[Fact] // arguments validated before the task starts; cancellation observed between services
	public void Async_Pipeline_Validates_Synchronously_And_Checks_Cancellation_Between_Services()
	{
		string source = """
			using System.Threading;
			using System.Threading.Tasks;
			using Microsoft.AspNetCore.Builder;

			namespace App;

			public sealed class UseOnly : IUseService
			{
				public int Order => 0;
				public void UseServices(WebApplication application) { }
				public Task UseServicesAsync(WebApplication application, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(PipelineStubs, source);
		string generated = GetSource(result, PipelineHint);

		Assert.DoesNotContain("public static async", generated, StringComparison.Ordinal);
		Assert.Contains("cancellationToken.ThrowIfCancellationRequested();", generated, StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact] // run, not read: a null application throws at the call, not in the returned task
	public void Async_Pipeline_Throws_ArgumentNullException_At_The_Call()
	{
		string source = """
			using System.Threading;
			using System.Threading.Tasks;
			using Microsoft.AspNetCore.Builder;

			namespace App;

			public sealed class UseOnly : IUseService
			{
				public int Order => 0;
				public void UseServices(WebApplication application) { }
				public Task UseServicesAsync(WebApplication application, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(PipelineStubs, source);
		AssertCompiles(result, output);
		using var image = new MemoryStream();
		Assert.True(output.Emit(image).Success);
		MethodInfo method = Assembly.Load(image.ToArray())
			.GetType("Microsoft.AspNetCore.Builder.GeneratedApplicationServiceExtensions", throwOnError: true)!
			.GetMethod("UseXServicesGeneratedAsync", BindingFlags.Public | BindingFlags.Static)!;

		TargetInvocationException thrown = Assert.Throws<TargetInvocationException>(() => method.Invoke(null, [null, CancellationToken.None]));
		Assert.IsType<ArgumentNullException>(thrown.InnerException);
	}

	[Fact] // the per-declaration step compares its model by value, so it stays cached
	public void UnrelatedEdit_Keeps_The_Declaration_Step_Cached()
	{
		string source = """
			using System.Composition;

			namespace App;

			public sealed class Module : IAddService
			{
			""" + AddServiceBody + """
			}

			public class ProtectedModule : IAddService
			{
				protected ProtectedModule() { }
			""" + AddServiceBody + """
			}
			""";

		CSharpCompilation compilation = CreateCompilation("test", [ServiceStubs, source]);
		GeneratorDriver driver = CSharpGeneratorDriver.Create(
			[new ServiceRegistrationGenerator().AsSourceGenerator()],
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
		driver = driver.RunGenerators(compilation);

		GeneratorRunResult run = driver
			.RunGenerators(compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("namespace Other { public sealed class Unrelated { } }")))
			.GetRunResult().Results[0];

		IncrementalGeneratorRunStep[] steps = [.. run.TrackedSteps["ServiceRegistrationTypes"]];
		Assert.NotEmpty(steps);
		Assert.All(
			steps.SelectMany(step => step.Outputs),
			output => Assert.True(
				output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
				$"step output was {output.Reason}"));
	}

	[Fact] // the pragma suppresses a DiagnosticId and an [Experimental] id, not only CS0612/CS0618
	public void Cache_Types_Behind_A_Diagnostic_Id_Are_Registered_And_Compile()
	{
		const string source = """
			using System;
			using System.Diagnostics.CodeAnalysis;

			namespace App;

			[Experimental("XPEXP01")]
			[CacheType("experimental")]
			public sealed class ExperimentalEntry { }

			[Obsolete("Old.", DiagnosticId = "XPOBS01")]
			[CacheType("obsolete")]
			public sealed class ObsoleteEntry { }

			[Experimental("XPEXP03")]
			public static class Preview
			{
				[CacheType("nested")]
				public sealed class NestedEntry { }
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(CacheStubs, source);
		string generated = GetSource(result, CacheTypesHint);

		Assert.Contains("[\"experimental\"] = typeof(global::App.ExperimentalEntry),", generated, StringComparison.Ordinal);
		Assert.Contains("[\"obsolete\"] = typeof(global::App.ObsoleteEntry),", generated, StringComparison.Ordinal);
		Assert.Contains("[\"nested\"] = typeof(global::App.Preview.NestedEntry),", generated, StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	// [Obsolete] on the TYPE itself (not just its constructor): `new global::App.OldModule()` in the generated file
	// would be CS0619 (error form) or CS0612/CS0618 (warning form, which breaks a warnings-as-errors consumer build).
	[Fact]
	public void Obsolete_Type_Should_Report_XSR001_And_Skip()
	{
		const string source = """
			using System;
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			[Obsolete("Replaced by NewModule.", true)]
			public sealed class OldModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);

		Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Id == "XSR001");
		Assert.Contains("global::App.OldModule", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.Contains("[Obsolete]", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.DoesNotContain("OldModule", GetSource(result, RegistrationHint), StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void Pipeline_Should_Instantiate_Every_IUseService_And_Sort_By_Order_At_Run_Time()
	{
		const string source = """
			using System.Threading;
			using System.Threading.Tasks;
			using Microsoft.AspNetCore.Builder;

			namespace App;

			public sealed class Zeta : IUseService
			{
				public int Order => 1;
				public void UseServices(WebApplication application) { }
				public Task UseServicesAsync(WebApplication application, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}

			public sealed class Alpha : IUseService
			{
				public int Order => 2;
				public void UseServices(WebApplication application) { }
				public Task UseServicesAsync(WebApplication application, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(PipelineStubs, source);
		string generated = GetSource(result, PipelineHint);

		Assert.Contains("internal static class GeneratedApplicationServiceExtensions", generated, StringComparison.Ordinal);
		Assert.Contains("UseXServicesGenerated(this global::Microsoft.AspNetCore.Builder.WebApplication application)", generated, StringComparison.Ordinal);
		Assert.Contains("UseXServicesGeneratedAsync(this global::Microsoft.AspNetCore.Builder.WebApplication application, global::System.Threading.CancellationToken cancellationToken = default)", generated, StringComparison.Ordinal);
		Assert.Contains("service.UseServices(application);", generated, StringComparison.Ordinal);
		Assert.Contains("await service.UseServicesAsync(application, cancellationToken).ConfigureAwait(false);", generated, StringComparison.Ordinal);
		// Instances are listed by name; the Order property decides the sequence at run time, with a stable sort.
		Assert.True(
			generated.IndexOf("new global::App.Alpha(),", StringComparison.Ordinal) < generated.IndexOf("new global::App.Zeta(),", StringComparison.Ordinal),
			"Instances are listed in ordinal order of their fully qualified names.");
		Assert.Contains("global::System.Linq.Enumerable.OrderBy(services, static service => service.Order)", generated, StringComparison.Ordinal);
		Assert.DoesNotContain(result.Results.SelectMany(r => r.GeneratedSources), s => s.HintName == RegistrationHint);
		AssertCompiles(result, output);
	}

	[Fact]
	public void Type_Implementing_Both_Contracts_Should_Appear_In_Both_Files()
	{
		const string source = """
			using System.Composition;
			using System.Threading;
			using System.Threading.Tasks;
			using Microsoft.AspNetCore.Builder;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public sealed class Module : IAddService, IUseService
			{
				public int Order => 0;
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
				public void UseServices(WebApplication application) { }
				public Task UseServicesAsync(WebApplication application, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, PipelineStubs, source);

		Assert.Contains("new global::App.Module()).AddServices(services);", GetSource(result, RegistrationHint), StringComparison.Ordinal);
		Assert.Contains("new global::App.Module(),", GetSource(result, PipelineHint), StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void IUseService_Without_Parameterless_Constructor_Should_Report_XSR001()
	{
		const string source = """
			using System.Threading;
			using System.Threading.Tasks;
			using Microsoft.AspNetCore.Builder;

			namespace App;

			public sealed class Ordered(int order) : IUseService
			{
				public int Order => order;
				public void UseServices(WebApplication application) { }
				public Task UseServicesAsync(WebApplication application, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(PipelineStubs, source);

		Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Id == "XSR001");
		Assert.Contains("IUseService", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.DoesNotContain("Ordered", GetSource(result, PipelineHint), StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void Cache_Names_Should_Follow_CacheType_Then_EventName_Then_Type_Name()
	{
		const string source = """
			using System;
			using System.Events;

			namespace App;

			[CacheType("orders.placed")]
			public sealed record OrderPlaced { }

			[CacheType]
			public sealed class Customer { }

			[CacheType]
			public readonly struct Money { }

			public sealed record Shipped : IEvent { }

			[EventName("billing.invoiced.v1")]
			public sealed record Invoiced : IEvent { }

			// [CacheType] on an event is ignored for naming: events are read back by their persisted name.
			[CacheType("audit.both"), EventName("ignored")]
			public sealed record Both : IEvent { }

			[CacheType, EventName("from.event")]
			public sealed record EventNamed : IEvent { }

			public abstract record AbstractEvent : IEvent { }

			public sealed class NotCached { }
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(CacheStubs, EventStubs, source);
		string generated = GetSource(result, CacheTypesHint);

		Assert.Contains("public static class TestCacheTypeRegistrations", generated, StringComparison.Ordinal);
		Assert.Contains("AddXTestCacheTypes(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)", generated, StringComparison.Ordinal);
		Assert.Contains("[assembly: global::System.Reflection.AssemblyMetadata(\"Xpandables.Event:ignored\", \"global::App.Both\")]", generated, StringComparison.Ordinal);
		Assert.Contains("[assembly: global::System.Reflection.AssemblyMetadata(\"Xpandables.CacheType:Money\", \"global::App.Money\")]", generated, StringComparison.Ordinal);
		Assert.Contains("[\"orders.placed\"] = typeof(global::App.OrderPlaced),", generated, StringComparison.Ordinal);
		Assert.Contains("[\"Customer\"] = typeof(global::App.Customer),", generated, StringComparison.Ordinal);
		Assert.Contains("[\"Money\"] = typeof(global::App.Money),", generated, StringComparison.Ordinal);
		Assert.Contains("[\"Shipped\"] = typeof(global::App.Shipped),", generated, StringComparison.Ordinal);
		Assert.Contains("[\"billing.invoiced.v1\"] = typeof(global::App.Invoiced),", generated, StringComparison.Ordinal);
		Assert.Contains("[\"ignored\"] = typeof(global::App.Both),", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("audit.both", generated, StringComparison.Ordinal);
		Assert.Contains("[\"from.event\"] = typeof(global::App.EventNamed),", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("AbstractEvent", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("NotCached", generated, StringComparison.Ordinal);
		Assert.Contains("global::Microsoft.Extensions.DependencyInjection.NetServiceCollectionExtensions.AddXCacheTypes(services, new global::System.CacheTypeRegistration(\"test\", types));", generated, StringComparison.Ordinal);
		Assert.Empty(result.Diagnostics);
		AssertCompiles(result, output);
	}

	[Fact]
	public void Duplicate_Cache_Name_Should_Report_XCT001_Once_Per_Pair()
	{
		const string source = """
			using System;

			namespace One
			{
				[CacheType]
				public sealed class Order { }
			}

			namespace Two
			{
				[CacheType]
				public sealed class Order { }

				[CacheType("Order")]
				public sealed class Renamed { }
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(CacheStubs, source);

		List<Diagnostic> duplicates = [.. result.Diagnostics.Where(d => d.Id == "XCT001")];
		Assert.Equal(3, duplicates.Count);
		Assert.All(duplicates, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
		Assert.Contains(duplicates, d => d.GetMessage().Contains("'global::One.Order' and 'global::Two.Order' share the cache type name 'Order'", StringComparison.Ordinal));
		Assert.Contains(duplicates, d => d.GetMessage().Contains("'global::One.Order' and 'global::Two.Renamed'", StringComparison.Ordinal));
		Assert.Contains(duplicates, d => d.GetMessage().Contains("'global::Two.Order' and 'global::Two.Renamed'", StringComparison.Ordinal));

		// The first full name wins in the emitted map, which stays valid C#.
		string generated = GetSource(result, CacheTypesHint);
		Assert.Equal(1, CountOccurrences(generated, "[\"Order\"] = typeof("));
		Assert.Contains("[\"Order\"] = typeof(global::One.Order),", generated, StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void Empty_Cache_Name_Should_Report_XCT002_And_Skip()
	{
		const string source = """
			using System;
			using System.Events;

			namespace App;

			[CacheType("  ")]
			public sealed class Blank { }

			[EventName("")]
			public sealed record Unnamed : IEvent { }
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(CacheStubs, EventStubs, source);

		List<Diagnostic> empty = [.. result.Diagnostics.Where(d => d.Id == "XCT002")];
		Assert.Equal(2, empty.Count);
		Assert.All(empty, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
		Assert.Contains(empty, d => d.GetMessage().Contains("global::App.Blank", StringComparison.Ordinal));
		Assert.Contains(empty, d => d.GetMessage().Contains("global::App.Unnamed", StringComparison.Ordinal));

		string generated = GetSource(result, CacheTypesHint);
		Assert.DoesNotContain("Blank", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("Unnamed", generated, StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void Event_Registry_Should_Carry_Names_Versions_And_Aliases()
	{
		const string source = """
			using System;
			using System.Events;

			namespace App;

			public sealed record Shipped : IEvent { }

			[EventName("billing.invoiced", Version = 3)]
			[EventNameAlias("billing.invoiced.v1"), EventNameAlias("Invoiced")]
			public sealed record Invoiced : IEvent { }

			[CacheType("orders.view")]
			public sealed record OrderView { }
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(CacheStubs, EventStubs, source);
		string generated = GetSource(result, CacheTypesHint);

		Assert.Contains("global::Microsoft.Extensions.DependencyInjection.IEventExtensions.AddXEventTypes(services, new global::System.Events.EventTypeRegistration(\"test\", new global::System.Events.EventTypeInfo[]", generated, StringComparison.Ordinal);
		Assert.Contains("new global::System.Events.EventTypeInfo(typeof(global::App.Invoiced), \"billing.invoiced\", 3, new string[] { \"billing.invoiced.v1\", \"Invoiced\" }),", generated, StringComparison.Ordinal);
		Assert.Contains("new global::System.Events.EventTypeInfo(typeof(global::App.Shipped), \"Shipped\", 1, global::System.Array.Empty<string>()),", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("EventTypeInfo(typeof(global::App.OrderView)", generated, StringComparison.Ordinal);
		Assert.Contains("[\"orders.view\"] = typeof(global::App.OrderView),", generated, StringComparison.Ordinal);
		Assert.Empty(result.Diagnostics);
		AssertCompiles(result, output);
	}

	[Fact]
	public void Duplicate_Event_Alias_Should_Report_XCT003_And_Keep_The_First_Claim()
	{
		const string source = """
			using System.Events;

			namespace App;

			[EventName("orders.placed")]
			public sealed record Placed : IEvent { }

			[EventName("orders.created"), EventNameAlias("orders.placed"), EventNameAlias("orders.old")]
			public sealed record Created : IEvent { }

			[EventName("orders.opened"), EventNameAlias("orders.old")]
			public sealed record Opened : IEvent { }
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(CacheStubs, EventStubs, source);

		List<Diagnostic> duplicates = [.. result.Diagnostics.Where(d => d.Id == "XCT003")];
		Assert.Equal(2, duplicates.Count);
		Assert.All(duplicates, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
		Assert.Contains(duplicates, d => d.GetMessage().Contains("'global::App.Placed' and 'global::App.Created' both resolve the event name 'orders.placed'", StringComparison.Ordinal));
		Assert.Contains(duplicates, d => d.GetMessage().Contains("'global::App.Created' and 'global::App.Opened' both resolve the event name 'orders.old'", StringComparison.Ordinal));

		// The second claim is left out: the emitted registry stays valid C#, and valid at run time.
		string generated = GetSource(result, CacheTypesHint);
		Assert.Contains("typeof(global::App.Created), \"orders.created\", 1, new string[] { \"orders.old\" }", generated, StringComparison.Ordinal);
		Assert.Contains("typeof(global::App.Opened), \"orders.opened\", 1, global::System.Array.Empty<string>()", generated, StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void Event_Version_Below_One_Should_Report_XCT004_And_Skip()
	{
		const string source = """
			using System.Events;

			namespace App;

			[EventName("orders.voided", Version = 0)]
			public sealed record Voided : IEvent { }

			public sealed record Kept : IEvent { }
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(CacheStubs, EventStubs, source);

		Diagnostic version = Assert.Single(result.Diagnostics, d => d.Id == "XCT004");
		Assert.Equal(DiagnosticSeverity.Error, version.Severity);
		Assert.Contains("'global::App.Voided' declares the event version 0", version.GetMessage(), StringComparison.Ordinal);
		string generated = GetSource(result, CacheTypesHint);
		Assert.DoesNotContain("Voided", generated, StringComparison.Ordinal);
		Assert.Contains("typeof(global::App.Kept)", generated, StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void Empty_Event_Alias_Should_Report_XCT002_And_Skip()
	{
		const string source = """
			using System.Events;

			namespace App;

			[EventNameAlias(" ")]
			public sealed record Blanked : IEvent { }

			public sealed record Kept : IEvent { }
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(CacheStubs, EventStubs, source);

		Diagnostic empty = Assert.Single(result.Diagnostics, d => d.Id == "XCT002");
		Assert.Contains("global::App.Blanked", empty.GetMessage(), StringComparison.Ordinal);
		Assert.DoesNotContain("Blanked", GetSource(result, CacheTypesHint), StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void No_Cache_File_When_CacheTypeAttribute_Is_Absent()
	{
		const string source = """
			namespace App;

			public sealed record Shipped : System.Events.IEvent { }
			""";

		(GeneratorDriverRunResult result, _) = Run(EventStubs, source);

		Assert.Empty(result.GeneratedTrees);
	}

	// A public nested IEvent implementer is registered under its containing type's name.
	[Fact]
	public void Public_Nested_Event_Should_Be_Registered_With_Its_Containing_Type()
	{
		const string source = """
			using System.Events;

			namespace App;

			public static class Outer
			{
				public sealed record Inner : IEvent;
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(CacheStubs, EventStubs, source);
		string generated = GetSource(result, CacheTypesHint);

		Assert.Equal(1, CountOccurrences(generated, "[\"Inner\"] = typeof(global::App.Outer.Inner),"));
		AssertCompiles(result, output);
	}

	// A partial cache type declared across two syntax trees is registered once, not once per part (ServiceTypeInfo
	// is a record; Execute's Distinct() collapses it, as it does for IAddService).
	[Fact]
	public void Partial_Cache_Type_Should_Be_Registered_Once()
	{
		const string partOne = """
			using System;

			namespace App;

			[CacheType("orders.split")]
			public sealed partial class SplitOrder { }
			""";

		const string partTwo = """
			namespace App;

			[System.Serializable]
			public sealed partial class SplitOrder { }
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(CacheStubs, partOne, partTwo);
		string generated = GetSource(result, CacheTypesHint);

		Assert.Equal(1, CountOccurrences(generated, "[\"orders.split\"] = typeof(global::App.SplitOrder),"));
		AssertCompiles(result, output);
	}

	// [Obsolete] (warning form) on a cache type does not block registration; typeof(...) against it
	// only warns (CS0612/CS0618), which EmitCacheTypes suppresses with a pragma around the generated entries.
	[Fact]
	public void Warning_Form_Obsolete_Event_Should_Be_Registered_And_Compile()
	{
		const string source = """
			using System;
			using System.Events;

			namespace App;

			[Obsolete("Superseded by RenamedEvent.")]
			public sealed record LegacyEvent : IEvent;
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(CacheStubs, EventStubs, source);
		string generated = GetSource(result, CacheTypesHint);

		Assert.Contains("[\"LegacyEvent\"] = typeof(global::App.LegacyEvent),", generated, StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	// The error form [Obsolete(message, true)] makes typeof(...) a compile error (CS0619) that no
	// pragma can suppress, so the type must be skipped silently rather than emitted.
	[Fact]
	public void Error_Form_Obsolete_Cache_Type_Should_Be_Excluded()
	{
		const string source = """
			using System;

			namespace App;

			[Obsolete("Removed.", true)]
			[CacheType]
			public sealed class GoneType { }
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(CacheStubs, source);
		string generated = GetSource(result, CacheTypesHint);

		Assert.DoesNotContain("GoneType", generated, StringComparison.Ordinal);
		Assert.Empty(result.Diagnostics);
		AssertCompiles(result, output);
	}

	// Cache types need no parameterless constructor: a positional record IEvent implementer must not report XSR001.
	[Fact]
	public void Positional_Record_Event_Should_Be_Registered_Without_XSR001()
	{
		const string source = """
			using System;
			using System.Events;

			namespace App;

			public sealed record Shipped(Guid Id) : IEvent;
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(CacheStubs, EventStubs, source);
		string generated = GetSource(result, CacheTypesHint);

		Assert.Contains("[\"Shipped\"] = typeof(global::App.Shipped),", generated, StringComparison.Ordinal);
		Assert.Empty(result.Diagnostics);
		AssertCompiles(result, output);
	}

	// SymbolDisplay.FormatLiteral must escape a name containing a quote and a backslash so the generated map compiles.
	[Fact]
	public void Cache_Name_With_Quote_And_Backslash_Should_Compile()
	{
		const string source = """
			using System;

			namespace App;

			[CacheType("a\"b\\c")]
			public sealed class Tricky { }
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(CacheStubs, source);

		Assert.Contains("[\"a\\\"b\\\\c\"] = typeof(global::App.Tricky),", GetSource(result, CacheTypesHint), StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void Each_Project_Registers_Its_Own_Events_And_Aliases_Are_Checked_Across_Projects()
	{
		CSharpCompilation contracts = CreateCompilation("Xpandables.Net", [CacheStubs, EventStubs]);

		// Internal: only the plugin can name it, so only the plugin's own registration lists it.
		const string pluginSource = """
			using System.Events;

			namespace Plugin;

			[EventName("plugin.shipped", Version = 2), EventNameAlias("plugin.sent"), EventNameAlias("shared.old")]
			internal sealed record PluginShipped : IEvent { }
			""";

		(GeneratorDriverRunResult pluginResult, Compilation plugin) = Run(CreateCompilation("Plugin", [pluginSource], contracts.ToMetadataReference()));
		Assert.Contains("public static class PluginCacheTypeRegistrations", GetSource(pluginResult, CacheTypesHint), StringComparison.Ordinal);
		Assert.Contains("new global::System.Events.EventTypeInfo(typeof(global::Plugin.PluginShipped), \"plugin.shipped\", 2, new string[] { \"plugin.sent\", \"shared.old\" }),", GetSource(pluginResult, CacheTypesHint), StringComparison.Ordinal);

		const string appSource = """
			using System.Events;

			namespace App;

			[EventName("app.placed"), EventNameAlias("shared.old")]
			public sealed record AppPlaced : IEvent { }
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(
			CreateCompilation("App", [appSource], contracts.ToMetadataReference(), EmitToImageReference(plugin)));

		// The plugin's index records its internal event's names: the claim on "shared.old" is reported here.
		Diagnostic duplicate = Assert.Single(result.Diagnostics, d => d.Id == "XCT003");
		Assert.Contains("'global::App.AppPlaced' and 'global::Plugin.PluginShipped' both resolve the event name 'shared.old'", duplicate.GetMessage(), StringComparison.Ordinal);
		Assert.Equal(Location.None, duplicate.Location);

		string generated = GetSource(result, CacheTypesHint);
		Assert.DoesNotContain("PluginShipped", generated.Substring(generated.IndexOf("namespace", StringComparison.Ordinal)), StringComparison.Ordinal);
		Assert.Contains("new global::System.Events.EventTypeInfo(typeof(global::App.AppPlaced), \"app.placed\", 1, new string[] { \"shared.old\" }),", generated, StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact] // two projects that do not see each other: the application that references both reports the clash
	public void Cache_Name_Shared_By_Two_References_Should_Report_XCT001_In_The_Application_Only()
	{
		CSharpCompilation contracts = CreateCompilation("Xpandables.Net", [CacheStubs]);
		MetadataReference contractsImage = EmitToImageReference(contracts);

		static string Plugin(string name) => $$"""
			namespace {{name}};

			[System.CacheType("order")]
			internal sealed class Order { }
			""";

		(GeneratorDriverRunResult first, Compilation a) = Run(CreateCompilation("PluginA", [Plugin("PluginA")], contractsImage));
		(GeneratorDriverRunResult second, Compilation b) = Run(CreateCompilation("PluginB", [Plugin("PluginB")], contractsImage));
		Assert.DoesNotContain(first.Diagnostics.Concat(second.Diagnostics), d => d.Id == "XCT001");

		// The library has cache types of its own, so it runs the check: only against its own names.
		CSharpCompilation library = CreateCompilation(
			"Lib",
			["namespace Lib; [System.CacheType(\"lib.thing\")] internal sealed class Thing { }"],
			contractsImage,
			EmitToImageReference(a),
			EmitToImageReference(b));
		CSharpCompilation application = library
			.WithAssemblyName("App")
			.WithOptions(library.Options.WithOutputKind(OutputKind.ConsoleApplication))
			.AddSyntaxTrees(CSharpSyntaxTree.ParseText("internal static class EntryPoint { private static void Main() { } }"));

		Assert.DoesNotContain(Run(library).Result.Diagnostics, d => d.Id == "XCT001");
		Diagnostic diagnostic = Assert.Single(Run(application).Result.Diagnostics, d => d.Id == "XCT001");
		Assert.Contains("'order'", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.Contains("'global::PluginA.Order' and 'global::PluginB.Order'", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public void Public_Types_Of_Xpandables_Dependent_References_Should_Be_Discovered()
	{
		// The contracts live in an assembly named like the real one; the plugin qualifies by referencing it.
		CSharpCompilation contracts = CreateCompilation("Xpandables.Net", [ServiceStubs, CacheStubs]);

		const string pluginSource = """
			using System;
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace Plugin;

			public sealed class PublicModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}

			internal sealed class InternalModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}

			public sealed class NeedsArgument(int value) : IAddService
			{
				public int Value => value;
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}

			[CacheType("plugin.order")]
			public sealed class PluginOrder { }

			[CacheType]
			internal sealed class HiddenOrder { }
			""";

		// The plugin runs the generator as well. Its service classes are internal and its cache-type class is named after it
		// (PluginCacheTypeRegistrations): none clashes with the application's (CS0436) or makes a call ambiguous (CS0121).
		(GeneratorDriverRunResult pluginResult, Compilation plugin) = Run(CreateCompilation("Plugin", [pluginSource], contracts.ToMetadataReference()));

		const string appSource = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public sealed class AppModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}

			[System.CacheType("app.order")]
			public sealed class AppOrder { }

			public static class Startup
			{
				public static IServiceCollection Configure(IServiceCollection services) =>
					services.AddXServicesGenerated().AddXAppCacheTypes();
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(
			CreateCompilation("App", [appSource], contracts.ToMetadataReference(), plugin.ToMetadataReference()));

		string registration = GetSource(result, RegistrationHint);
		Assert.Contains("new global::App.AppModule()).AddServices(services);", registration, StringComparison.Ordinal);
		Assert.Contains("new global::Plugin.PublicModule()).AddServices(services);", registration, StringComparison.Ordinal);
		Assert.DoesNotContain("InternalModule", registration, StringComparison.Ordinal);
		Assert.DoesNotContain("NeedsArgument", registration, StringComparison.Ordinal);

		Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Id == "XSR001");
		Assert.Contains("global::Plugin.NeedsArgument", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.Equal(Location.None, diagnostic.Location);

		string cacheTypes = GetSource(result, CacheTypesHint);
		// Each project registers its own cache types, internal ones included: the plugin's are not the application's.
		Assert.Contains("[\"app.order\"] = typeof(global::App.AppOrder),", cacheTypes, StringComparison.Ordinal);
		Assert.DoesNotContain("PluginOrder", cacheTypes, StringComparison.Ordinal);
		string pluginCacheTypes = GetSource(pluginResult, CacheTypesHint);
		Assert.Contains("[\"plugin.order\"] = typeof(global::Plugin.PluginOrder),", pluginCacheTypes, StringComparison.Ordinal);
		Assert.Contains("[\"HiddenOrder\"] = typeof(global::Plugin.HiddenOrder),", pluginCacheTypes, StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void References_Unrelated_To_Xpandables_Should_Not_Be_Walked()
	{
		// Same contracts, but neither assembly name nor references carry the "Xpandables." prefix.
		CSharpCompilation contracts = CreateCompilation("Contracts", [ServiceStubs]);

		const string otherSource = """
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace Other;

			public sealed class OtherModule : System.Composition.IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}
			""";

		CSharpCompilation other = CreateCompilation("Other", [otherSource], contracts.ToMetadataReference());

		(GeneratorDriverRunResult result, Compilation output) = Run(
			CreateCompilation("App", ["namespace App;"], contracts.ToMetadataReference(), other.ToMetadataReference()));

		Assert.DoesNotContain("OtherModule", GetSource(result, RegistrationHint), StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	// A cache name reused across the plugin and the application is XCT001, not a silent overwrite.
	[Fact]
	public void Cache_Name_Shared_Between_Reference_And_Application_Should_Report_XCT001()
	{
		CSharpCompilation contracts = CreateCompilation("Xpandables.Net", [ServiceStubs, CacheStubs]);

		const string pluginSource = """
			using System;

			namespace Plugin;

			[CacheType("order")]
			public sealed class PluginOrder { }
			""";

		(_, Compilation plugin) = Run(CreateCompilation("Plugin", [pluginSource], contracts.ToMetadataReference()));

		const string appSource = """
			using System;

			namespace App;

			[CacheType("order")]
			public sealed class AppOrder { }
			""";

		(GeneratorDriverRunResult result, _) = Run(
			CreateCompilation("App", [appSource], contracts.ToMetadataReference(), plugin.ToMetadataReference()));

		Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Id == "XCT001");
		Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
		string message = diagnostic.GetMessage();
		Assert.Contains("global::App.AppOrder", message, StringComparison.Ordinal);
		Assert.Contains("global::Plugin.PluginOrder", message, StringComparison.Ordinal);
		Assert.Contains("order", message, StringComparison.Ordinal);
	}

	// The generated code's global:: names resolve through an assembly's default ("global") alias only; a reference
	// bound solely through an extern alias is skipped, or DiscoverReferenced would emit a global:: name that cannot
	// resolve.
	[Fact]
	public void Reference_Bound_Only_Through_Extern_Alias_Should_Not_Be_Walked()
	{
		CSharpCompilation contracts = CreateCompilation("Xpandables.Net", [ServiceStubs]);

		const string pluginSource = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace Plugin;

			public sealed class PluginModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}
			""";

		CSharpCompilation plugin = CreateCompilation("Plugin", [pluginSource], contracts.ToMetadataReference());
		MetadataReference aliasedPlugin = plugin.ToMetadataReference().WithAliases(["PluginAlias"]);

		(GeneratorDriverRunResult result, Compilation output) = Run(
			CreateCompilation("App", ["namespace App;"], contracts.ToMetadataReference(), aliasedPlugin));

		Assert.DoesNotContain("PluginModule", GetSource(result, RegistrationHint), StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	// The other reference tests pass the plugin/contracts compilations as compilation-to-compilation references
	// (ToMetadataReference()). This exercises the real NuGet/ProjectReference shape instead, where the generator only
	// ever sees metadata (PE) symbols for referenced assemblies.
	[Fact]
	public void Public_Types_Of_Xpandables_Dependent_References_Via_Metadata_Image_Should_Be_Discovered()
	{
		CSharpCompilation contracts = CreateCompilation("Xpandables.Net", [ServiceStubs, CacheStubs]);
		MetadataReference contractsImage = EmitToImageReference(contracts);

		const string pluginSource = """
			using System;
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace Plugin;

			public sealed class PublicModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}

			internal sealed class InternalModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}

			[CacheType("plugin.order")]
			public sealed class PluginOrder { }
			""";

		CSharpCompilation plugin = CreateCompilation("Plugin", [pluginSource], contractsImage);
		MetadataReference pluginImage = EmitToImageReference(plugin);

		const string appSource = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public sealed class AppModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}

			[System.CacheType("app.order")]
			public sealed class AppOrder { }

			public static class Startup
			{
				public static IServiceCollection Configure(IServiceCollection services) =>
					services.AddXServicesGenerated().AddXAppCacheTypes();
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(
			CreateCompilation("App", [appSource], contractsImage, pluginImage));

		Assert.Equal(["global::App.AppModule", "global::Plugin.PublicModule"], Instantiated(GetSource(result, RegistrationHint)));

		string[] cacheEntries = [.. System.Text.RegularExpressions.Regex
			.Matches(GetSource(result, CacheTypesHint), @"\[""[^""]*""\] = typeof\([^)]*\),")
			.Select(static m => m.Value)];
		Assert.Equal(["[\"app.order\"] = typeof(global::App.AppOrder),"], cacheEntries);
		AssertCompiles(result, output);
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

	[Fact]
	public void ServiceGenerator_WithoutContracts_EmitsNothing()
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			"NoServices",
			[CSharpSyntaxTree.ParseText("""
				namespace Other
				{
					public interface IAddService { }
					public sealed class Registrar : IAddService { }
				}
				""")],
			[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

		(GeneratorDriverRunResult result, _) = Run(compilation);

		Assert.Empty(result.GeneratedTrees);
		Assert.Empty(result.Diagnostics);
	}

	private static (GeneratorDriverRunResult Result, Compilation Output) Run(params string[] sources) =>
		Run(CreateCompilation("test", sources));

	private static (GeneratorDriverRunResult Result, Compilation Output) Run(Compilation compilation)
	{
		GeneratorDriver driver = CSharpGeneratorDriver.Create(new ServiceRegistrationGenerator())
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);

		return (driver.GetRunResult(), output);
	}

	/// <summary>
	/// Emits <paramref name="compilation"/> to a real PE image and wraps it in a <see cref="MetadataReference"/>,
	/// so a dependent compilation only ever sees metadata (PE) symbols for its types — the shape a NuGet package
	/// or a built ProjectReference actually has, as opposed to <see cref="Compilation.ToMetadataReference"/>'s
	/// compilation-to-compilation (source) symbols.
	/// </summary>
	[Fact]
	public void InternalsVisibleTo_TestProjectCallsTheLibrarysEntryPoint()
	{
		Compilation library = Run(CreateCompilation(
			"Lib",
			[ServiceStubs, """
				[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Lib.Tests")]

				namespace Lib;

				public sealed class LibServices : System.Composition.IAddService
				{
					public void AddServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services) { }
					public void AddServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services, Microsoft.Extensions.Configuration.IConfiguration configuration) { }
				}
				"""])).Output;
		Compilation tests = Run(CreateCompilation(
			"Lib.Tests",
			["""
				using Microsoft.Extensions.DependencyInjection;

				namespace Lib.Tests;

				public static class Uses
				{
					public static IServiceCollection Register(IServiceCollection services) => services.AddXServicesGenerated();
				}
				"""],
			EmitToImageReference(library))).Output;

		Assert.Empty(tests.GetDiagnostics().Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning));
	}

	[Fact] // endpoint routes registered by generated code, with constructor injection
	public void EndpointRoutes_AreRegistered_WithConstructorInjection_InExecutables()
	{
		const string source = """
			using Microsoft.AspNetCore.Routing;

			namespace App;

			public static class Program { public static void Main() { } }

			public sealed class Clock { }

			public sealed class OrdersRoute(Clock clock) : IMinimalEndpointRoute
			{
				public void AddRoutes(IEndpointRouteBuilder app) => _ = clock;
			}

			internal sealed class AdminRoute : IMinimalEndpointRoute
			{
				public void AddRoutes(IEndpointRouteBuilder app) { }
			}

			public abstract class BaseRoute : IMinimalEndpointRoute
			{
				public abstract void AddRoutes(IEndpointRouteBuilder app);
			}

			public sealed class GenericRoute<T> : IMinimalEndpointRoute
			{
				public void AddRoutes(IEndpointRouteBuilder app) { }
			}
			""";

		CSharpCompilation compilation = CreateCompilation("App", [RouteStubs, source]);
		(GeneratorDriverRunResult result, Compilation output) = Run(compilation.WithOptions(compilation.Options.WithOutputKind(OutputKind.ConsoleApplication)));
		string generated = GetSource(result, EndpointRoutesHint);

		Assert.Contains("AddXMinimalEndpointRoutesGenerated(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)", generated, StringComparison.Ordinal);
		// TryAddEnumerable: calling the method twice does not map every route twice.
		Assert.Contains("TryAddEnumerable(services, global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Transient<global::Microsoft.AspNetCore.Routing.IMinimalEndpointRoute, global::App.OrdersRoute>());", generated, StringComparison.Ordinal);
		Assert.Contains("TryAddEnumerable(services, global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Transient<global::Microsoft.AspNetCore.Routing.IMinimalEndpointRoute, global::App.AdminRoute>());", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("BaseRoute", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("GenericRoute", generated, StringComparison.Ordinal);
		Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Id == "XSR001");
		AssertCompiles(result, output);
	}

	[Fact] // these routes are reported, not skipped silently (nor failing at run time)
	public void EndpointRoutes_ThatCannotBeRegistered_ReportXSR002()
	{
		const string source = """
			using System;
			using Microsoft.AspNetCore.Routing;

			namespace App;

			public static class Program { public static void Main() { } }

			public static class Outer
			{
				private sealed class PrivateRoute : IMinimalEndpointRoute { public void AddRoutes(IEndpointRouteBuilder app) { } }
			}

			public struct StructRoute : IMinimalEndpointRoute { public void AddRoutes(IEndpointRouteBuilder app) { } }

			public sealed class HiddenConstructorRoute : IMinimalEndpointRoute
			{
				private HiddenConstructorRoute() { }
				public void AddRoutes(IEndpointRouteBuilder app) { }
			}

			[Obsolete("old")]
			public sealed class ObsoleteRoute : IMinimalEndpointRoute { public void AddRoutes(IEndpointRouteBuilder app) { } }

			[Obsolete("gone", true)]
			public sealed class RemovedRoute : IMinimalEndpointRoute { public void AddRoutes(IEndpointRouteBuilder app) { } }

			[System.Diagnostics.CodeAnalysis.Experimental("XPEXP04")]
			public sealed class ExperimentalRoute : IMinimalEndpointRoute { public void AddRoutes(IEndpointRouteBuilder app) { } }

			public sealed class Area<T>
			{
				public sealed class NestedRoute : IMinimalEndpointRoute { public void AddRoutes(IEndpointRouteBuilder app) { } }
			}

			public sealed class GoodRoute : IMinimalEndpointRoute { public void AddRoutes(IEndpointRouteBuilder app) { } }
			""";

		CSharpCompilation compilation = CreateCompilation("App", [RouteStubs, source]);
		(GeneratorDriverRunResult result, Compilation output) = Run(compilation.WithOptions(compilation.Options.WithOutputKind(OutputKind.ConsoleApplication)));
		string generated = GetSource(result, EndpointRoutesHint);

		string[] reported = [.. result.Diagnostics.Where(d => d.Id == "XSR002").Select(d => d.GetMessage()).Order()];
		Assert.Equal(6, reported.Length);
		Assert.Contains(reported, message => message.Contains("NestedRoute", StringComparison.Ordinal) && message.Contains("generic type", StringComparison.Ordinal));
		Assert.Contains("global::App.ExperimentalRoute", generated, StringComparison.Ordinal);
		Assert.Contains(reported, message => message.Contains("PrivateRoute", StringComparison.Ordinal));
		Assert.Contains(reported, message => message.Contains("StructRoute", StringComparison.Ordinal));
		Assert.Contains(reported, message => message.Contains("HiddenConstructorRoute", StringComparison.Ordinal));
		Assert.Contains(reported, message => message.Contains("ObsoleteRoute", StringComparison.Ordinal));
		Assert.Contains(reported, message => message.Contains("RemovedRoute", StringComparison.Ordinal));
		Assert.Contains("global::App.GoodRoute", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("ObsoleteRoute", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("HiddenConstructorRoute", generated, StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void EndpointRoutes_LibraryWithoutRoutes_EmitsNothing()
	{
		(GeneratorDriverRunResult result, _) = Run(RouteStubs, "namespace Lib { public sealed class Nothing { } }");

		Assert.Equal(string.Empty, GetSource(result, EndpointRoutesHint));
	}

	[Fact]
	public void Executable_GetsEmptyEntryPoints_LibraryDoesNot()
	{
		const string empty = "namespace App { public static class Nothing { public static void Main() { } } }";
		CSharpCompilation library = CreateCompilation("Lib", [ServiceStubs, empty]);

		(GeneratorDriverRunResult libraryResult, _) = Run(library);
		(GeneratorDriverRunResult applicationResult, Compilation application) = Run(library.WithOptions(library.Options.WithOutputKind(OutputKind.ConsoleApplication)));

		Assert.Empty(libraryResult.GeneratedTrees);
		Assert.Contains("AddXServicesGenerated", GetSource(applicationResult, RegistrationHint), StringComparison.Ordinal);
		Assert.Empty(application.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
	}

	private static MetadataReference EmitToImageReference(Compilation compilation)
	{
		using var stream = new MemoryStream();
		EmitResult emitResult = compilation.Emit(stream);
		Assert.True(emitResult.Success, string.Join(Environment.NewLine, emitResult.Diagnostics));
		return MetadataReference.CreateFromImage(stream.ToArray());
	}

	private static CSharpCompilation CreateCompilation(string assemblyName, string[] sources, params MetadataReference[] references) =>
		CSharpCompilation.Create(
			assemblyName,
			sources.Select(static s => CSharpSyntaxTree.ParseText(s)),
			[.. GetReferences(), .. references],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

	// A library with nothing to register gets no entry point file: its text is then empty.
	private static string GetSource(GeneratorDriverRunResult result, string hintName) =>
		result.Results
			.SelectMany(r => r.GeneratedSources)
			.SingleOrDefault(s => s.HintName == hintName)
			.SourceText?
			.ToString() ?? string.Empty;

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
			Add(Assembly.Load(name).Location);
		}

		return [.. refs];
	}
}
