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
using System.Generators;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace System.Rests;

/// <summary>The Xpandables.Rests contracts a compilation references, or <see langword="null"/> when it has nothing to complete.</summary>
internal sealed class RestContracts
{
	private RestContracts(
		INamedTypeSymbol request, INamedTypeSymbol attribute, INamedTypeSymbol builder, IMethodSymbol build,
		INamedTypeSymbol stream, INamedTypeSymbol paged, INamedTypeSymbol streamDeserializer, INamedTypeSymbol pagedDeserializer)
	{
		Request = request;
		Attribute = attribute;
		Builder = builder;
		Build = build;
		Stream = stream;
		Paged = paged;
		StreamDeserializer = streamDeserializer;
		PagedDeserializer = pagedDeserializer;
	}

	public INamedTypeSymbol Request { get; }
	public INamedTypeSymbol Attribute { get; }
	public INamedTypeSymbol Builder { get; }
	public IMethodSymbol Build { get; }
	public INamedTypeSymbol Stream { get; }
	public INamedTypeSymbol Paged { get; }
	public INamedTypeSymbol StreamDeserializer { get; }
	public INamedTypeSymbol PagedDeserializer { get; }

	/// <summary>
	/// The contracts, unless Xpandables.Rests is not referenced or <paramref name="compilation"/> is Xpandables.Rests itself
	/// (whose requests implement the contracts by hand).
	/// </summary>
	public static RestContracts? From(Compilation compilation)
	{
		if (compilation.GetTypeByMetadataName("System.Rests.IRestRequest") is not { } request
			|| SymbolEqualityComparer.Default.Equals(request.ContainingAssembly, compilation.Assembly)
			|| compilation.GetTypeByMetadataName("System.Rests.RestAttribute") is not { } attribute
			|| compilation.GetTypeByMetadataName("System.Rests.IRestAttributeBuilder") is not { } builder
			|| builder.GetMembers("Build").OfType<IMethodSymbol>().FirstOrDefault() is not { } build
			|| compilation.GetTypeByMetadataName("System.Rests.IRestRequestStream`1") is not { } stream
			|| compilation.GetTypeByMetadataName("System.Rests.IRestRequestStreamPaged`1") is not { } paged
			|| compilation.GetTypeByMetadataName("System.Rests.IRestStreamDeserializer`1") is not { } streamDeserializer
			|| compilation.GetTypeByMetadataName("System.Rests.IRestStreamPagedDeserializer`1") is not { } pagedDeserializer)
		{
			return null;
		}

		return new RestContracts(request, attribute, builder, build, stream, paged, streamDeserializer, pagedDeserializer);
	}
}

/// <summary>
/// What the RestRequestGenerator completes a request with: the <c>[Rest…]</c> attribute its
/// <c>IRestAttributeBuilder.Build</c> rebuilds, and the deserializer interfaces of its streamed responses. The generator
/// and the XRR005 analyzer share it, so that they agree on which requests must be <c>partial</c>.
/// </summary>
/// <remarks>
/// <para>The builder is implemented where the attribute is declared: on an abstract or concrete request declaring one, not
/// on the requests deriving from it, which inherit it. A request declaring its own attribute re-implements it (the most
/// derived attribute wins), unless it implements <c>Build</c> itself. A request whose attribute comes from a base compiled
/// without the generator is completed with that attribute.</para>
/// <para>The deserializer interface is added where the stream contract is introduced, unless the request already implements
/// it (by hand, or through a base completed in another assembly).</para>
/// </remarks>
internal sealed class RestRequestShape
{
	internal const string GeneratorName = "Xpandables.Generators";

	private RestRequestShape(AttributeData? attribute, IReadOnlyList<INamedTypeSymbol> deserializers, IReadOnlyList<DiagnosticInfo> problems)
	{
		Attribute = attribute;
		Deserializers = deserializers;
		Problems = problems;
	}

	/// <summary>The attribute <c>Build</c> rebuilds, or <see langword="null"/>.</summary>
	public AttributeData? Attribute { get; }

	/// <summary>The closed deserializer interfaces to add.</summary>
	public IReadOnlyList<INamedTypeSymbol> Deserializers { get; }

	/// <summary>XRR001, XRR003 and XRR004 reports.</summary>
	public IReadOnlyList<DiagnosticInfo> Problems { get; }

	/// <summary>Whether a partial declaration is to be generated.</summary>
	public bool NeedsGeneration => Attribute is not null || Deserializers.Count > 0;

	public static readonly DiagnosticDescriptor AttributeNotRebuilt = new(
		"XRR001",
		"REST attribute cannot be rebuilt",
		"The attribute '{1}' of '{0}' cannot be rebuilt by generated code ({2}); make it accessible, or implement IRestAttributeBuilder",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	public static readonly DiagnosticDescriptor FileLocalRequest = new(
		"XRR002",
		"REST request is file-local",
		"'{0}' is file-local: a generated partial declaration cannot complete it; declare it internal or public",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	public static readonly DiagnosticDescriptor StreamElementUnreachable = new(
		"XRR003",
		"Stream element type not accessible",
		"The element type '{1}' of the stream request '{0}' is not accessible from generated code: implement {2} on the request, or make the type accessible",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	public static readonly DiagnosticDescriptor SeveralAttributes = new(
		"XRR004",
		"Several REST attributes",
		"'{0}' has several REST attributes ({1}): keep one, or implement IRestAttributeBuilder",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	public static readonly DiagnosticDescriptor NotPartial = new(
		"XRR005",
		"REST request must be partial",
		"'{0}' is completed by the RestRequestGenerator ({1}): declare '{2}' partial (the request and every type containing it must be)",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true,
		description: "The generator implements IRestAttributeBuilder from the request's [Rest…] attribute, and the stream deserializer of a streamed response, in a partial declaration of the request.");

	/// <summary>The shape of <paramref name="type"/>, or <see langword="null"/> when it is not a request.</summary>
	public static RestRequestShape? Of(INamedTypeSymbol type, Compilation compilation, RestContracts contracts)
	{
		if (type is not { TypeKind: TypeKind.Class or TypeKind.Struct, IsStatic: false }
			|| !type.AllInterfaces.Contains(contracts.Request, SymbolEqualityComparer.Default))
		{
			return null;
		}

		var problems = new List<DiagnosticInfo>();
		AttributeData? attribute = AttributeOf(type, compilation, contracts, problems);
		if (attribute is not null && Unreachable(attribute, type, compilation) is { } reason)
		{
			problems.Add(DiagnosticInfo.Create(
				AttributeNotRebuilt, type.Locations.FirstOrDefault(), type.ToDisplayString(), attribute.AttributeClass?.ToDisplayString() ?? "?", reason));
			attribute = null;
		}

		var deserializers = new List<INamedTypeSymbol>();
		AddDeserializer(type, compilation, contracts.Stream, contracts.StreamDeserializer, deserializers, problems);
		AddDeserializer(type, compilation, contracts.Paged, contracts.PagedDeserializer, deserializers, problems);
		return new RestRequestShape(attribute, deserializers, problems);
	}

	/// <summary>The first of <paramref name="type"/> and the types containing it that is not declared partial.</summary>
	public static INamedTypeSymbol? NotPartialIn(INamedTypeSymbol type, CancellationToken cancellationToken)
	{
		for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
		{
			foreach (SyntaxReference reference in current.DeclaringSyntaxReferences)
			{
				if (reference.GetSyntax(cancellationToken) is TypeDeclarationSyntax declaration
					&& !declaration.Modifiers.Any(SyntaxKind.PartialKeyword))
				{
					return current;
				}
			}
		}

		return null;
	}

	/// <summary>What the generator completes the request with, for XRR005.</summary>
	public string Summary() => string.Join(", ", Interfaces(SymbolDisplayFormat.MinimallyQualifiedFormat));

	/// <summary>The interfaces the generated declaration adds, named in <paramref name="format"/>.</summary>
	public IEnumerable<string> Interfaces(SymbolDisplayFormat format)
	{
		if (Attribute is not null)
		{
			yield return format == SymbolDisplayFormat.FullyQualifiedFormat ? "global::System.Rests.IRestAttributeBuilder" : "IRestAttributeBuilder";
		}

		foreach (INamedTypeSymbol deserializer in Deserializers)
		{
			yield return deserializer.ToDisplayString(format);
		}
	}

	private static AttributeData? AttributeOf(INamedTypeSymbol type, Compilation compilation, RestContracts contracts, List<DiagnosticInfo> problems)
	{
		INamedTypeSymbol? builder = BuilderOwner(type, contracts);

		// Built by hand on the request itself (Build, or an override of a base's virtual Build): it keeps priority.
		if (SymbolEqualityComparer.Default.Equals(builder, type))
		{
			return null;
		}

		for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
		{
			if (!SymbolEqualityComparer.Default.Equals(current, type) && SymbolEqualityComparer.Default.Equals(current, builder))
			{
				return null; // inherits the builder of a base
			}

			List<AttributeData> declared = [.. current.GetAttributes().Where(data => DerivesFrom(data.AttributeClass, contracts.Attribute))];
			if (declared.Count == 0)
			{
				continue;
			}

			bool own = SymbolEqualityComparer.Default.Equals(current, type);

			// A request of this compilation declaring the attribute is completed itself; its derived requests inherit it.
			if (!own
				&& SymbolEqualityComparer.Default.Equals(current.ContainingAssembly, compilation.Assembly)
				&& current.AllInterfaces.Contains(contracts.Request, SymbolEqualityComparer.Default))
			{
				return null;
			}

			if (declared.Count > 1)
			{
				problems.Add(DiagnosticInfo.Create(
					SeveralAttributes, type.Locations.FirstOrDefault(), type.ToDisplayString(), string.Join(", ", declared.Select(data => data.AttributeClass?.Name))));
				return null;
			}

			// A base compiled without the generator: its attribute applies when its usage is Inherited, as for
			// GetCustomAttributes(inherit: true).
			return own || IsInherited(declared[0].AttributeClass!) ? declared[0] : null;
		}

		return null;
	}

	/// <summary>
	/// The type whose <c>Build</c> the request runs: the one implementing <c>IRestAttributeBuilder.Build</c>, or the most
	/// derived type overriding that method; <see langword="null"/> when the request does not implement the interface (the
	/// compilation never holds the generator's own output).
	/// </summary>
	private static INamedTypeSymbol? BuilderOwner(INamedTypeSymbol type, RestContracts contracts)
	{
		if (!type.AllInterfaces.Contains(contracts.Builder, SymbolEqualityComparer.Default)
			|| type.FindImplementationForInterfaceMember(contracts.Build) is not IMethodSymbol implementation)
		{
			return null;
		}

		for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
		{
			if (SymbolEqualityComparer.Default.Equals(current, implementation.ContainingType)
				|| current.GetMembers(implementation.Name).OfType<IMethodSymbol>().Any(method => Overrides(method, implementation)))
			{
				return current;
			}
		}

		return implementation.ContainingType;
	}

	private static bool Overrides(IMethodSymbol method, IMethodSymbol implementation)
	{
		for (IMethodSymbol? overridden = method.OverriddenMethod; overridden is not null; overridden = overridden.OverriddenMethod)
		{
			if (SymbolEqualityComparer.Default.Equals(overridden, implementation))
			{
				return true;
			}
		}

		return false;
	}

	private static void AddDeserializer(
		INamedTypeSymbol type,
		Compilation compilation,
		INamedTypeSymbol contract,
		INamedTypeSymbol deserializer,
		List<INamedTypeSymbol> deserializers,
		List<DiagnosticInfo> problems)
	{
		if (type.AllInterfaces.FirstOrDefault(implemented => SymbolEqualityComparer.Default.Equals(implemented.OriginalDefinition, contract))
			is not { } stream)
		{
			return;
		}

		INamedTypeSymbol closed = deserializer.Construct(stream.TypeArguments[0]);
		if (type.AllInterfaces.Contains(closed, SymbolEqualityComparer.Default))
		{
			return;
		}

		// Introduced by a request of this compilation: completed there, inherited here.
		if (type.BaseType is { } baseType
			&& SymbolEqualityComparer.Default.Equals(baseType.ContainingAssembly, compilation.Assembly)
			&& baseType.AllInterfaces.Contains(stream, SymbolEqualityComparer.Default))
		{
			return;
		}

		ITypeSymbol element = stream.TypeArguments[0];
		if (!Reachability.IsReachable(element, compilation, type))
		{
			problems.Add(DiagnosticInfo.Create(
				StreamElementUnreachable,
				type.Locations.FirstOrDefault(),
				type.ToDisplayString(),
				element.ToDisplayString(),
				closed.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
			return;
		}

		deserializers.Add(closed);
	}

	private static bool DerivesFrom(INamedTypeSymbol? type, INamedTypeSymbol baseType)
	{
		for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
		{
			if (SymbolEqualityComparer.Default.Equals(current, baseType))
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>The <c>AttributeUsage.Inherited</c> of the attribute class (or of the nearest base that declares one).</summary>
	private static bool IsInherited(INamedTypeSymbol attributeClass)
	{
		for (INamedTypeSymbol? current = attributeClass; current is not null; current = current.BaseType)
		{
			if (current.GetAttributes().FirstOrDefault(data => data.AttributeClass?.ToDisplayString() == "System.AttributeUsageAttribute") is { } usage)
			{
				return usage.NamedArguments.FirstOrDefault(argument => argument.Key == "Inherited").Value.Value as bool? ?? true;
			}
		}

		return true;
	}

	/// <summary>Why code generated inside <paramref name="type"/> cannot rebuild the attribute, or <see langword="null"/>.</summary>
	private static string? Unreachable(AttributeData data, INamedTypeSymbol type, Compilation compilation)
	{
		if (data.AttributeClass is not { } attributeClass || !Reachability.IsReachable(attributeClass, compilation, type))
		{
			return "its type is not accessible";
		}

		if (data.AttributeConstructor is not { } constructor || !compilation.IsSymbolAccessibleWithin(constructor, type))
		{
			return "its constructor is not accessible";
		}

		foreach (TypedConstant constant in data.ConstructorArguments.Concat(data.NamedArguments.Select(argument => argument.Value)))
		{
			if (!ConstantIsNameable(constant, type, compilation))
			{
				return "an argument names a type that is not accessible";
			}
		}

		foreach (KeyValuePair<string, TypedConstant> argument in data.NamedArguments)
		{
			ISymbol? member = null;
			for (INamedTypeSymbol? current = attributeClass; current is not null && member is null; current = current.BaseType)
			{
				member = current.GetMembers(argument.Key).FirstOrDefault();
			}

			if (member is IPropertySymbol { SetMethod: { } setter } ? !compilation.IsSymbolAccessibleWithin(setter, type)
				: member is not null && !compilation.IsSymbolAccessibleWithin(member, type))
			{
				return $"its member '{argument.Key}' is not accessible";
			}
		}

		return null;
	}

	private static bool ConstantIsNameable(TypedConstant constant, INamedTypeSymbol within, Compilation compilation) =>
		constant.Kind switch
		{
			TypedConstantKind.Array => constant.IsNull || constant.Values.All(value => ConstantIsNameable(value, within, compilation)),
			TypedConstantKind.Type => constant.Value is not ITypeSymbol type || Reachability.IsReachable(type, compilation, within),
			TypedConstantKind.Enum => constant.Type is null || Reachability.IsReachable(constant.Type, compilation, within),
			_ => true,
		};
}
