/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Collections.Immutable;
using System.Generators;
using System.Runtime.CompilerServices;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace System.Composition;

/// <summary>
/// Incremental source generator that discovers the service modules, endpoint routes and cache types of Xpandables.Net at
/// compile time and writes their registration code, so nothing is discovered by reflection. Contracts are matched by metadata name, so the generator never references Xpandables.Net;
/// each contract family present in the compilation gets its own generated extension class.
/// </summary>
[Generator]
public sealed class ServiceRegistrationGenerator : IIncrementalGenerator
{
	private const string AddServiceMetadataName = "System.Composition.IAddService";
	private const string UseServiceMetadataName = "Microsoft.AspNetCore.Builder.IUseService";
	private const string EndpointRouteMetadataName = "Microsoft.AspNetCore.Routing.IMinimalEndpointRoute";
	private const string CacheTypeAttributeMetadataName = "System.CacheTypeAttribute";
	private const string EventMetadataName = "System.Events.IEvent";
	private const string EventNameAttributeMetadataName = "System.Events.EventNameAttribute";

	private static readonly DiagnosticDescriptor _unregistrableService = new(
		"XSR001",
		"Service type cannot be registered",
		"'{0}' implements {1} but is not registered: {2}",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor _unregistrableRoute = new(
		"XSR002",
		"Endpoint route cannot be registered",
		"'{0}' implements IMinimalEndpointRoute but is not registered: {1}",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor _duplicateCacheName = new(
		"XCT001",
		"Duplicate cache type name",
		"'{1}' and '{2}' share the cache type name '{0}'; give one of them a distinct name ([EventName] for events, [CacheType] otherwise)",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor _emptyCacheName = new(
		"XCT002",
		"Cache type name is empty",
		"'{0}' declares an empty or whitespace cache type name",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	/// <summary>The tracking name of the step that turns one type declaration into its model.</summary>
	internal const string TypesStep = "ServiceRegistrationTypes";

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<Discovery> declared = context.SyntaxProvider.CreateSyntaxProvider(
			static (node, _) => IsCandidate(node),
			static (ctx, cancellationToken) => DiscoverDeclared(ctx, cancellationToken))
			.WithTrackingName(TypesStep);

		// Combined with the whole Compilation, as HandlerSourceGenerator does: the output step needs it to look up
		// the contract types and to walk the referenced assemblies, so it re-runs on every compilation change; the
		// per-declaration transform above stays cached and the emitted text only changes when the model does.
		IncrementalValueProvider<(Compilation Left, ImmutableArray<Discovery> Right)> combined =
			context.CompilationProvider.Combine(declared.Collect());

		context.RegisterSourceOutput(combined, static (spc, source) => Execute(source.Left, source.Right, spc));
	}

	private static bool IsCandidate(SyntaxNode node) =>
		node is TypeDeclarationSyntax declaration
		&& declaration is ClassDeclarationSyntax or RecordDeclarationSyntax or StructDeclarationSyntax
		&& (declaration.BaseList is not null || declaration.AttributeLists.Count > 0);

	private static Discovery DiscoverDeclared(GeneratorSyntaxContext ctx, CancellationToken cancellationToken)
	{
		if (ctx.SemanticModel.GetDeclaredSymbol(ctx.Node, cancellationToken) is not INamedTypeSymbol type)
		{
			return Discovery.Empty;
		}

		Compilation compilation = ctx.SemanticModel.Compilation;
		KnownTypes known = KnownTypes.For(compilation);
		if (!known.Any)
		{
			return Discovery.Empty;
		}

		var types = new List<ServiceTypeInfo>();
		var diagnostics = new List<DiagnosticInfo>();

		// The first source location, not this node's: every part of a partial type then yields the same diagnostic,
		// which Execute collapses (DiagnosticInfo compares by value).
		Location location = type.Locations.FirstOrDefault(static l => l.IsInSource) ?? Location.None;
		Classify(type, known, compilation, compilation.IsSymbolAccessibleWithin(type, compilation.Assembly), location, types, diagnostics);

		return types.Count == 0 && diagnostics.Count == 0
			? Discovery.Empty
			: new Discovery(types.ToEquatableArray(), diagnostics.ToEquatableArray());
	}

	private static void Classify(
		INamedTypeSymbol type,
		KnownTypes known,
		Compilation compilation,
		bool accessible,
		Location location,
		List<ServiceTypeInfo> types,
		List<DiagnosticInfo> diagnostics)
	{
		bool declaredHere = SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly);

		// IsGenericType is true for a type nested in a generic one too: generated code cannot name it.
		bool insideGeneric = type.ContainingType?.IsGenericType ?? false;

		// Endpoint routes are built by the container (constructor injection). One the application declares but that
		// cannot be registered is reported; an abstract or generic route is a base, silently skipped.
		if (known.EndpointRoute is { } endpointRoute
			&& !type.IsAbstract
			&& !type.IsStatic
			&& type.TypeParameters.IsEmpty
			&& Implements(type, endpointRoute))
		{
			if (RouteProblem(type, accessible, insideGeneric) is not { } problem)
			{
				types.Add(new ServiceTypeInfo(
					type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					type.Name,
					ServiceKind.EndpointRoute,
					string.Join(", ", Usage.SuppressedIds(type).Items)));
			}
			else if (declaredHere)
			{
				diagnostics.Add(DiagnosticInfo.Create(_unregistrableRoute, location, type.ToDisplayString(), problem));
			}
		}

		if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct)
			|| type.IsAbstract
			|| type.IsStatic
			// A file-local type — or a type nested inside one, which is invisible outside the declaring file too
			// but does not itself report IsFileLocal — is invisible outside its declaring file (CS0234 from the
			// generated file). A ref struct cannot be cast to an interface (CS0030). Both are unusable, silently.
			|| Reachability.IsFileLocal(type)
			|| type.IsRefLikeType
			|| !type.TypeParameters.IsEmpty
			|| !accessible)
		{
			return;
		}

		string fullName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
		string suppressed = string.Join(", ", Usage.SuppressedIds(type).Items);

		foreach ((INamedTypeSymbol? contract, ServiceKind kind) in known.Services)
		{
			if (contract is null || !Implements(type, contract))
			{
				continue;
			}

			// One nested in a generic type is reported only where it is declared: a referenced library's would warn in
			// every application.
			string? problem = insideGeneric
				? declaredHere ? NestedInGeneric : null
				: ConstructionProblem(type, compilation);

			if (problem is null && !insideGeneric)
			{
				types.Add(new ServiceTypeInfo(fullName, type.Name, kind, suppressed));
			}
			else if (problem is not null)
			{
				diagnostics.Add(DiagnosticInfo.Create(_unregistrableService, location, fullName, contract.Name, problem));
			}
		}

		if (insideGeneric)
		{
			return;
		}

		if (known.CacheTypeAttribute is null)
		{
			return;
		}

		AttributeData? cacheType = FindAttribute(type, known.CacheTypeAttribute);
		bool isEvent = known.Event is not null && Implements(type, known.Event);
		if (cacheType is null && !isEvent)
		{
			return;
		}

		// typeof(global::X) against an error-form [Obsolete(message, true)] type is CS0619, which no pragma can
		// suppress; skip it silently, like a file-local type. The warning form is still registered: the generated
		// file disables the ids the reference raises (see Usage.SuppressedIds).
		if (Usage.IsErrorObsolete(type))
		{
			return;
		}

		// Events are read back by their persisted name (IEvent.GetEventName(): [EventName] else type.Name), so
		// [CacheType("name")] must never override it; [CacheType] only names non-event cache entries.
		string name = isEvent
			? FirstStringArgument(FindAttribute(type, known.EventNameAttribute)) ?? type.Name
			: FirstStringArgument(cacheType) ?? type.Name;

		if (string.IsNullOrWhiteSpace(name))
		{
			diagnostics.Add(DiagnosticInfo.Create(_emptyCacheName, location, fullName));
			return;
		}

		types.Add(new ServiceTypeInfo(fullName, name, ServiceKind.CacheType, suppressed));
	}

	private const string NestedInGeneric = "it is nested in a generic type; move it out";

	/// <summary>Why the generated code cannot register <paramref name="type"/> as an endpoint route, or null.</summary>
	private static string? RouteProblem(INamedTypeSymbol type, bool accessible, bool insideGeneric)
	{
		if (insideGeneric)
		{
			return NestedInGeneric;
		}

		if (Reachability.IsFileLocal(type) || !accessible)
		{
			return "it is not accessible from generated code; make it internal or public";
		}

		if (type.TypeKind != TypeKind.Class)
		{
			return "the container builds classes only; make it a class";
		}

		if (Usage.IsObsolete(type))
		{
			return ObsoleteProblem;
		}

		return type.InstanceConstructors.Any(static constructor =>
				constructor.DeclaredAccessibility == Accessibility.Public && !HasAttribute(constructor, ObsoleteAttributeMetadataName))
			? null
			: "the container needs a public constructor";
	}

	private static AttributeData? FindAttribute(INamedTypeSymbol type, INamedTypeSymbol? attributeClass) =>
		attributeClass is null
			? null
			: type.GetAttributes().FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, attributeClass));

	private static string? FirstStringArgument(AttributeData? attribute) =>
		attribute is { ConstructorArguments.Length: > 0 } ? attribute.ConstructorArguments[0].Value as string : null;

	private static bool Implements(INamedTypeSymbol type, INamedTypeSymbol contract) =>
		type.AllInterfaces.Contains(contract, SymbolEqualityComparer.Default);

	private const string ObsoleteAttributeMetadataName = "System.ObsoleteAttribute";

	/// <summary>
	/// Why the generated code cannot call <c>new T()</c> on <paramref name="type"/> and have the result compile
	/// clean, under nullable and warnings-as-errors, or null. <paramref name="type"/> and its containing types must
	/// not be <c>[Obsolete]</c> (either form: the generated code references the type by its fully qualified name, and
	/// the compiler checks every qualifier), and the constructor must be accessible, parameterless, not <c>[Obsolete]</c>
	/// (error or warning form — either breaks the consumer's build), and, when <paramref name="type"/> has required
	/// members (its own or inherited), marked <c>[SetsRequiredMembers]</c> (otherwise they are left unset: CS9035).
	/// </summary>
	private static string? ConstructionProblem(INamedTypeSymbol type, Compilation compilation)
	{
		if (Usage.IsObsolete(type))
		{
			return ObsoleteProblem;
		}

		bool hasRequiredMembers = RequiredMembers.Any(type);

		// A struct without a declared parameterless constructor uses the implicit one, which carries none of the
		// attributes checked below and so is always usable — unless required members force the issue anyway.
		if (type.IsValueType && type.InstanceConstructors.All(static c => c.Parameters.Length > 0))
		{
			return hasRequiredMembers ? RequiredMembersProblem : null;
		}

		if (type.InstanceConstructors.Any(c =>
			c.Parameters.Length == 0
			&& compilation.IsSymbolAccessibleWithin(c, compilation.Assembly)
			&& !HasAttribute(c, ObsoleteAttributeMetadataName)
			&& (!hasRequiredMembers || RequiredMembers.SetBy(c))))
		{
			return null;
		}

		return hasRequiredMembers
			? RequiredMembersProblem
			: "it has no accessible parameterless constructor that is not [Obsolete]";
	}

	private const string ObsoleteProblem = "it or a containing type is [Obsolete]";

	private const string RequiredMembersProblem =
		"it has required members and no accessible parameterless constructor marked [SetsRequiredMembers]";

	private static bool HasAttribute(ISymbol symbol, string metadataName) =>
		symbol.GetAttributes().Any(a =>
			a.AttributeClass is { } attributeClass
			&& attributeClass.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == "global::" + metadataName);

	private static void Execute(Compilation compilation, ImmutableArray<Discovery> declared, SourceProductionContext context)
	{
		KnownTypes known = KnownTypes.For(compilation);
		if (!known.Any)
		{
			// None of the contracts is referenced: nothing to register, and no referenced assembly to walk.
			return;
		}

		var types = new List<ServiceTypeInfo>();
		var diagnostics = new List<DiagnosticInfo>();

		foreach (Discovery discovery in declared)
		{
			types.AddRange(discovery.Types.Items);
			diagnostics.AddRange(discovery.Diagnostics.Items);
		}

		DiscoverReferenced(compilation, known, types, diagnostics, context.CancellationToken);

		// Distinct collapses the parts of a partial type: each reports at the type's first location.
		foreach (DiagnosticInfo diagnostic in diagnostics.Distinct())
		{
			context.ReportDiagnostic(diagnostic.ToDiagnostic());
		}

		// Distinct collapses the parts of a partial type (ServiceTypeInfo is a record: value equality); the
		// ordinal sort makes the output deterministic.
		ServiceTypeInfo[] all = [.. types.Distinct().OrderBy(static t => t.FullyQualifiedName, StringComparer.Ordinal)];

		// An application gets every entry point, so its documented call compiles before the first service exists. A
		// library gets one only when it has something to register: an empty one in a library and another in its test
		// project (InternalsVisibleTo) would make the call ambiguous (CS0121) in the test project.
		bool executable = compilation.Options.OutputKind is not (OutputKind.DynamicallyLinkedLibrary or OutputKind.NetModule);
		if (known.AddService is not null && (executable || all.Any(static t => t.Kind == ServiceKind.AddService)))
		{
			context.AddSource("Services.Registration.g.cs", EmitRegistration(all));
		}

		if (known.UseService is not null && (executable || all.Any(static t => t.Kind == ServiceKind.UseService)))
		{
			context.AddSource("Services.Pipeline.g.cs", EmitPipeline(all));
		}

		if (known.EndpointRoute is not null && (executable || all.Any(static t => t.Kind == ServiceKind.EndpointRoute)))
		{
			context.AddSource("Services.EndpointRoutes.g.cs", EmitEndpointRoutes(all));
		}

		if (known.CacheTypeAttribute is not null && (executable || all.Any(static t => t.Kind == ServiceKind.CacheType)))
		{
			context.AddSource("Services.CacheTypes.g.cs", EmitCacheTypes(SelectCacheTypes(all, context)));
		}
	}

	/// <summary>
	/// Walks the referenced assemblies that are, or directly reference, an Xpandables assembly: no other direct
	/// reference can implement the contracts. Only direct references are inspected — an assembly whose types
	/// implement a contract only through a base class declared in an intermediate assembly, without itself
	/// referencing an <c>Xpandables.*</c> assembly, is not scanned. An assembly bound only through an extern
	/// alias (no <c>global</c> alias) is skipped too: the generated code's <c>global::</c> names could not
	/// resolve to it. Only types accessible from the compilation are kept; the others could not be instantiated
	/// by the generated code. Their XSR001 warnings have no source location.
	/// </summary>
	private static void DiscoverReferenced(
		Compilation compilation,
		KnownTypes known,
		List<ServiceTypeInfo> types,
		List<DiagnosticInfo> diagnostics,
		CancellationToken cancellationToken)
	{
		foreach (IAssemblySymbol assembly in compilation.SourceModule.ReferencedAssemblySymbols)
		{
			cancellationToken.ThrowIfCancellationRequested();

			ImmutableArray<string> aliases = compilation.GetMetadataReference(assembly)?.Properties.Aliases
				?? [];
			if (!aliases.IsEmpty && !aliases.Contains("global"))
			{
				continue;
			}

			if (IsXpandables(assembly.Name)
				|| assembly.Modules.Any(static m => m.ReferencedAssemblies.Any(static r => IsXpandables(r.Name))))
			{
				DiscoverNamespace(assembly.GlobalNamespace, compilation, known, types, diagnostics);
			}
		}
	}

	private static bool IsXpandables(string assemblyName) =>
		assemblyName.StartsWith("Xpandables.", StringComparison.Ordinal);

	private static void DiscoverNamespace(
		INamespaceSymbol ns,
		Compilation compilation,
		KnownTypes known,
		List<ServiceTypeInfo> types,
		List<DiagnosticInfo> diagnostics)
	{
		foreach (INamespaceSymbol child in ns.GetNamespaceMembers())
		{
			DiscoverNamespace(child, compilation, known, types, diagnostics);
		}

		foreach (INamedTypeSymbol type in ns.GetTypeMembers())
		{
			DiscoverType(type, compilation, known, types, diagnostics);
		}
	}

	private static void DiscoverType(
		INamedTypeSymbol type,
		Compilation compilation,
		KnownTypes known,
		List<ServiceTypeInfo> types,
		List<DiagnosticInfo> diagnostics)
	{
		// An inaccessible type hides its nested types too: prune the whole branch.
		if (!compilation.IsSymbolAccessibleWithin(type, compilation.Assembly))
		{
			return;
		}

		Classify(type, known, compilation, accessible: true, Location.None, types, diagnostics);

		foreach (INamedTypeSymbol nested in type.GetTypeMembers())
		{
			DiscoverType(nested, compilation, known, types, diagnostics);
		}
	}

	private static string EmitRegistration(ServiceTypeInfo[] all)
	{
		ServiceTypeInfo[] services = [.. all.Where(static t => t.Kind == ServiceKind.AddService)];
		var sb = new StringBuilder();

		sb.Append("""
// <auto-generated/>
#nullable enable

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers the <c>IAddService</c> implementations discovered at compile time.</summary>
internal static class GeneratedServiceRegistrationExtensions
{
    /// <summary>Calls <c>AddServices(services, configuration)</c> on a new instance of every discovered <c>IAddService</c>.</summary>
    public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddXServicesGenerated(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services, global::Microsoft.Extensions.Configuration.IConfiguration configuration)
    {
        global::System.ArgumentNullException.ThrowIfNull(services);
        global::System.ArgumentNullException.ThrowIfNull(configuration);


""");
		foreach (ServiceTypeInfo service in services)
		{
			sb.Append("        ((global::System.Composition.IAddService)new ").Append(service.FullyQualifiedName).AppendLine("()).AddServices(services, configuration);");
		}

		sb.Append("""
        return services;
    }

    /// <summary>Calls <c>AddServices(services)</c> on a new instance of every discovered <c>IAddService</c>.</summary>
    public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddXServicesGenerated(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)
    {
        global::System.ArgumentNullException.ThrowIfNull(services);


""");
		foreach (ServiceTypeInfo service in services)
		{
			sb.Append("        ((global::System.Composition.IAddService)new ").Append(service.FullyQualifiedName).AppendLine("()).AddServices(services);");
		}

		sb.Append("""
        return services;
    }
}

""");
		return Crlf(sb, services);
	}

	// Raw literals take the line endings of this file as checked out, AppendLine those of the build machine. The
	// entries' types may be [Obsolete] (warning form), carry a DiagnosticId, or be [Experimental]: the file disables the
	// ids they raise (see Usage.SuppressedIds) right after its header.
	private static string Crlf(StringBuilder sb, IEnumerable<ServiceTypeInfo> entries)
	{
		string text = GeneratedText.Crlf(sb.ToString());
		string pragma = Usage.Pragma(
			entries.SelectMany(static entry => entry.DiagnosticIds.Split(_idSeparator, StringSplitOptions.RemoveEmptyEntries)),
			"\r\n");
		const string header = "#nullable enable\r\n";
		int at = text.IndexOf(header, StringComparison.Ordinal) + header.Length;
		return pragma.Length == 0 ? text : text.Insert(at, pragma);
	}

	private static readonly string[] _idSeparator = [", "];

	private static string EmitEndpointRoutes(ServiceTypeInfo[] all)
	{
		var sb = new StringBuilder();

		sb.Append("""
// <auto-generated/>
#nullable enable

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers the <c>IMinimalEndpointRoute</c> implementations discovered at compile time.</summary>
internal static class GeneratedEndpointRouteExtensions
{
    /// <summary>Registers every discovered <c>IMinimalEndpointRoute</c> once (TryAddEnumerable) as a transient service, built by the container; <c>UseXMinimalEndpointRoutes</c> maps them.</summary>
    public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddXMinimalEndpointRoutesGenerated(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)
    {
        global::System.ArgumentNullException.ThrowIfNull(services);


""");
		foreach (ServiceTypeInfo route in all.Where(static t => t.Kind == ServiceKind.EndpointRoute))
		{
			sb.Append("        global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddEnumerable(services, global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Transient<global::Microsoft.AspNetCore.Routing.IMinimalEndpointRoute, ")
				.Append(route.FullyQualifiedName).AppendLine(">());");
		}

		sb.Append("""
        return services;
    }
}

""");
		return Crlf(sb, all.Where(static t => t.Kind == ServiceKind.EndpointRoute));
	}

	private static string EmitPipeline(ServiceTypeInfo[] all)
	{
		var sb = new StringBuilder();

		sb.Append("""
// <auto-generated/>
#nullable enable

namespace Microsoft.AspNetCore.Builder;

/// <summary>Applies the <c>IUseService</c> implementations discovered at compile time, in ascending <c>Order</c>.</summary>
internal static class GeneratedApplicationServiceExtensions
{
    /// <summary>Calls <c>UseServices(application)</c> on a new instance of every discovered <c>IUseService</c>, in ascending <c>Order</c>.</summary>
    public static global::Microsoft.AspNetCore.Builder.WebApplication UseXServicesGenerated(this global::Microsoft.AspNetCore.Builder.WebApplication application)
    {
        global::System.ArgumentNullException.ThrowIfNull(application);

        foreach (global::Microsoft.AspNetCore.Builder.IUseService service in CreateServices())
        {
            service.UseServices(application);
        }

        return application;
    }

    /// <summary>Awaits <c>UseServicesAsync(application, cancellationToken)</c> on a new instance of every discovered <c>IUseService</c>, in ascending <c>Order</c>.</summary>
    public static global::System.Threading.Tasks.Task<global::Microsoft.AspNetCore.Builder.WebApplication> UseXServicesGeneratedAsync(this global::Microsoft.AspNetCore.Builder.WebApplication application, global::System.Threading.CancellationToken cancellationToken = default)
    {
        global::System.ArgumentNullException.ThrowIfNull(application);

        return UseServicesCoreAsync(application, cancellationToken);
    }

    private static async global::System.Threading.Tasks.Task<global::Microsoft.AspNetCore.Builder.WebApplication> UseServicesCoreAsync(global::Microsoft.AspNetCore.Builder.WebApplication application, global::System.Threading.CancellationToken cancellationToken)
    {
        foreach (global::Microsoft.AspNetCore.Builder.IUseService service in CreateServices())
        {
            cancellationToken.ThrowIfCancellationRequested();
            await service.UseServicesAsync(application, cancellationToken).ConfigureAwait(false);
        }

        return application;
    }

    // Enumerable.OrderBy is a stable sort: services with the same Order keep the fully-qualified-name order below.
    private static global::System.Collections.Generic.IEnumerable<global::Microsoft.AspNetCore.Builder.IUseService> CreateServices()
    {
        global::Microsoft.AspNetCore.Builder.IUseService[] services = new global::Microsoft.AspNetCore.Builder.IUseService[]
        {

""");
		foreach (ServiceTypeInfo service in all.Where(static t => t.Kind == ServiceKind.UseService))
		{
			sb.Append("            new ").Append(service.FullyQualifiedName).AppendLine("(),");
		}

		sb.Append("""
        };

        return global::System.Linq.Enumerable.OrderBy(services, static service => service.Order);
    }
}

""");
		return Crlf(sb, all.Where(static t => t.Kind == ServiceKind.UseService));
	}

	/// <summary>
	/// Keeps the first type of each cache name (ordinal order of full names) and reports XCT001 once for every pair
	/// sharing a name. The error fails the build; the map is still emitted so the log shows XCT001, not CS1061.
	/// </summary>
	private static List<ServiceTypeInfo> SelectCacheTypes(ServiceTypeInfo[] all, SourceProductionContext context)
	{
		var selected = new List<ServiceTypeInfo>();

		foreach (IGrouping<string, ServiceTypeInfo> group in all
			.Where(static t => t.Kind == ServiceKind.CacheType)
			.GroupBy(static t => t.Name, StringComparer.Ordinal))
		{
			ServiceTypeInfo[] members = [.. group];
			selected.Add(members[0]);

			for (int i = 0; i < members.Length; i++)
			{
				for (int j = i + 1; j < members.Length; j++)
				{
					context.ReportDiagnostic(Diagnostic.Create(
						_duplicateCacheName,
						Location.None,
						group.Key,
						members[i].FullyQualifiedName,
						members[j].FullyQualifiedName));
				}
			}
		}

		return selected;
	}

	private static string EmitCacheTypes(List<ServiceTypeInfo> cacheTypes)
	{
		var sb = new StringBuilder();

		sb.Append("""
// <auto-generated/>
#nullable enable

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers the cache types discovered at compile time.</summary>
internal static class GeneratedCacheTypeExtensions
{
    /// <summary>Registers a singleton <c>ICacheTypeResolver</c> mapping every discovered cache type name to its type.</summary>
    public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddXCacheTypesGenerated(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)
    {
        global::System.ArgumentNullException.ThrowIfNull(services);

        var types = new global::System.Collections.Generic.Dictionary<string, global::System.Type>(global::System.StringComparer.Ordinal)
        {

""");
		foreach (ServiceTypeInfo cacheType in cacheTypes)
		{
			sb.Append("            [")
				.Append(SymbolDisplay.FormatLiteral(cacheType.Name, quote: true))
				.Append("] = typeof(")
				.Append(cacheType.FullyQualifiedName)
				.AppendLine("),");
		}

		sb.Append("""
        };

        services.AddSingleton<global::System.ICacheTypeResolver>(new global::System.CacheTypeResolver(types));
        return services;
    }
}

""");
		return Crlf(sb, cacheTypes);
	}

	/// <summary>The contract types of the compilation; null when the defining assembly is not referenced.</summary>
	private sealed class KnownTypes
	{
		// Looked up once per compilation, not once per candidate declaration.
		private static readonly ConditionalWeakTable<Compilation, KnownTypes> _cache = new();

		public static KnownTypes For(Compilation compilation) =>
			_cache.GetValue(compilation, static c => new KnownTypes(c));

		private KnownTypes(Compilation compilation)
		{
			AddService = compilation.GetTypeByMetadataName(AddServiceMetadataName);
			UseService = compilation.GetTypeByMetadataName(UseServiceMetadataName);
			EndpointRoute = compilation.GetTypeByMetadataName(EndpointRouteMetadataName);
			CacheTypeAttribute = compilation.GetTypeByMetadataName(CacheTypeAttributeMetadataName);
			Event = compilation.GetTypeByMetadataName(EventMetadataName);
			EventNameAttribute = compilation.GetTypeByMetadataName(EventNameAttributeMetadataName);
			Services = [(AddService, ServiceKind.AddService), (UseService, ServiceKind.UseService)];
		}

		public INamedTypeSymbol? AddService { get; }

		public INamedTypeSymbol? UseService { get; }

		public INamedTypeSymbol? EndpointRoute { get; }

		public INamedTypeSymbol? CacheTypeAttribute { get; }

		public INamedTypeSymbol? Event { get; }

		public INamedTypeSymbol? EventNameAttribute { get; }

		/// <summary>Whether any contract is referenced by the compilation.</summary>
		public bool Any => AddService is not null || UseService is not null || EndpointRoute is not null || CacheTypeAttribute is not null || Event is not null || EventNameAttribute is not null;

		/// <summary>The contracts whose implementations are instantiated with their parameterless constructor.</summary>
		public ImmutableArray<(INamedTypeSymbol? Contract, ServiceKind Kind)> Services { get; }
	}

	private enum ServiceKind
	{
		AddService,
		UseService,
		EndpointRoute,
		CacheType
	}

	/// <summary>
	/// One discovered type. <see cref="Name"/> is the cache name for <see cref="ServiceKind.CacheType"/>, the simple
	/// type name otherwise; <see cref="DiagnosticIds"/> lists, comma-separated, the ids a reference to the type raises
	/// (see <c>Usage.SuppressedIds</c>). Strings only, so the model compares by value and holds no symbol alive.
	/// </summary>
	private sealed record ServiceTypeInfo(string FullyQualifiedName, string Name, ServiceKind Kind, string DiagnosticIds);

	/// <summary>What one declaration contributes; compares by value, so the per-declaration step stays cached.</summary>
	private sealed record Discovery(EquatableArray<ServiceTypeInfo> Types, EquatableArray<DiagnosticInfo> Diagnostics)
	{
		public static Discovery Empty { get; } = new(default, default);
	}
}
