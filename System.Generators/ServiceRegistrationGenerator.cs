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
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace System.Composition;

/// <summary>
/// Incremental source generator that replaces the reflection-based discovery of Xpandables.Net with compile-time
/// registration code. Contracts are matched by metadata name, so the generator never references Xpandables.Net;
/// each contract family present in the compilation gets its own generated extension class.
/// </summary>
[Generator]
public sealed class ServiceRegistrationGenerator : IIncrementalGenerator
{
	private const string AddServiceMetadataName = "System.Composition.IAddService";

	private static readonly DiagnosticDescriptor _noParameterlessConstructor = new(
		"XSR001",
		"Service type has no accessible parameterless constructor",
		"'{0}' implements {1} but has no accessible parameterless constructor; it is not registered",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<Discovery> declared = context.SyntaxProvider.CreateSyntaxProvider(
			static (node, _) => IsCandidate(node),
			static (ctx, cancellationToken) => DiscoverDeclared(ctx, cancellationToken));

		// Combined with the whole Compilation, as HandlerSourceGenerator does: the output step needs it to look up
		// the contract types, so it re-runs on every compilation change; the per-declaration transform above stays
		// cached and the emitted text only changes when the discovered model does.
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
		var types = new List<ServiceTypeInfo>();
		var diagnostics = new List<Diagnostic>();

		// The first source location, not this node's: every part of a partial type then yields the same
		// diagnostic, and Execute collapses them with Distinct.
		Location location = type.Locations.FirstOrDefault(static l => l.IsInSource) ?? Location.None;
		Classify(type, new KnownTypes(compilation), compilation, location, types, diagnostics);

		return types.Count == 0 && diagnostics.Count == 0
			? Discovery.Empty
			: new Discovery([.. types], [.. diagnostics]);
	}

	private static void Classify(
		INamedTypeSymbol type,
		KnownTypes known,
		Compilation compilation,
		Location location,
		List<ServiceTypeInfo> types,
		List<Diagnostic> diagnostics)
	{
		if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct)
			|| type.IsAbstract
			|| type.IsStatic
			|| HasTypeParameters(type)
			|| !compilation.IsSymbolAccessibleWithin(type, compilation.Assembly))
		{
			return;
		}

		string fullName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

		foreach ((INamedTypeSymbol? contract, ServiceKind kind) in known.Services)
		{
			if (contract is null || !Implements(type, contract))
			{
				continue;
			}

			if (HasAccessibleParameterlessConstructor(type, compilation))
			{
				types.Add(new ServiceTypeInfo(fullName, type.Name, kind));
			}
			else
			{
				diagnostics.Add(Diagnostic.Create(_noParameterlessConstructor, location, fullName, contract.Name));
			}
		}
	}

	private static bool HasTypeParameters(INamedTypeSymbol type)
	{
		for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
		{
			if (current.TypeParameters.Length > 0)
			{
				return true;
			}
		}

		return false;
	}

	private static bool Implements(INamedTypeSymbol type, INamedTypeSymbol contract) =>
		type.AllInterfaces.Contains(contract, SymbolEqualityComparer.Default);

	private static bool HasAccessibleParameterlessConstructor(INamedTypeSymbol type, Compilation compilation) =>
		type.InstanceConstructors.Any(c => c.Parameters.Length == 0 && compilation.IsSymbolAccessibleWithin(c, compilation.Assembly))
		// A struct without a declared parameterless constructor is always default-constructible.
		|| (type.IsValueType && type.InstanceConstructors.All(static c => c.Parameters.Length > 0));

	private static void Execute(Compilation compilation, ImmutableArray<Discovery> declared, SourceProductionContext context)
	{
		var known = new KnownTypes(compilation);
		var types = new List<ServiceTypeInfo>();
		var diagnostics = new List<Diagnostic>();

		foreach (Discovery discovery in declared)
		{
			types.AddRange(discovery.Types);
			diagnostics.AddRange(discovery.Diagnostics);
		}

		foreach (Diagnostic diagnostic in diagnostics.Distinct())
		{
			context.ReportDiagnostic(diagnostic);
		}

		// Distinct collapses the parts of a partial type; the ordinal sort makes the output deterministic.
		ServiceTypeInfo[] all = [.. types.Distinct().OrderBy(static t => t.FullyQualifiedName, StringComparer.Ordinal)];

		if (known.AddService is not null)
		{
			context.AddSource("Services.Registration.g.cs", EmitRegistration(all));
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
		return sb.ToString();
	}

	/// <summary>The contract types of the compilation; null when the defining assembly is not referenced.</summary>
	private sealed class KnownTypes
	{
		public KnownTypes(Compilation compilation)
		{
			AddService = compilation.GetTypeByMetadataName(AddServiceMetadataName);
			Services = [(AddService, ServiceKind.AddService)];
		}

		public INamedTypeSymbol? AddService { get; }

		/// <summary>The contracts whose implementations are instantiated with their parameterless constructor.</summary>
		public ImmutableArray<(INamedTypeSymbol? Contract, ServiceKind Kind)> Services { get; }
	}

	private enum ServiceKind
	{
		AddService
	}

	/// <summary>One discovered type. Strings only, so the model compares by value and holds no symbol alive.</summary>
	private sealed record ServiceTypeInfo(string FullyQualifiedName, string Name, ServiceKind Kind);

	private sealed record Discovery(ImmutableArray<ServiceTypeInfo> Types, ImmutableArray<Diagnostic> Diagnostics)
	{
		public static Discovery Empty { get; } = new([], []);
	}
}
