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
using System.Globalization;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace System.Rests;

/// <summary>
/// Generates, for an assembly that declares REST requests, the metadata the Xpandables.Rests runtime reads instead of
/// reflecting over them: each request's <c>[Rest…]</c> attribute rebuilt as code, and the closed deserializer of the
/// elements of a streamed or paged response. A module initializer registers them in <c>System.Rests.RestRequests</c>.
/// </summary>
/// <remarks>
/// <para>Every non-abstract class or struct implementing <c>System.Rests.IRestRequest</c> is registered; its attribute is
/// the first one deriving from <c>RestAttribute</c> on the type or its base types, as <c>GetCustomAttribute(inherit:
/// true)</c> finds it. A request implementing <c>IRestAttributeBuilder</c> builds its own attribute at run time. A generic
/// request is registered by its definition; the deserializer of a generic stream request is not generated (XRR003).</para>
/// <para>Nothing is generated without the <c>System.Rests</c> contracts, nor in the assembly that declares them.</para>
/// </remarks>
[Generator]
public sealed class RestRequestGenerator : IIncrementalGenerator
{
	/// <summary>The tracking name of the step that turns one type declaration into its model.</summary>
	internal const string TypesStep = "RestRequestTypes";

	private const string RequestMetadataName = "System.Rests.IRestRequest";
	private const string AttributeMetadataName = "System.Rests.RestAttribute";
	private const string BuilderMetadataName = "System.Rests.IRestAttributeBuilder";
	private const string StreamMetadataName = "System.Rests.IRestRequestStream`1";
	private const string PagedMetadataName = "System.Rests.IRestRequestStreamPaged`1";
	private static readonly SymbolDisplayFormat NameFormat = SymbolDisplayFormat.FullyQualifiedFormat;

	private static readonly DiagnosticDescriptor AttributeNotRebuilt = new(
		"XRR001",
		"REST attribute cannot be rebuilt",
		"The attribute '{1}' of '{0}' cannot be rebuilt by generated code ({2}) and is not registered; make it reachable, or implement IRestAttributeBuilder",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor InaccessibleRequest = new(
		"XRR002",
		"REST request not accessible from generated code",
		"'{0}' is not accessible from the generated registration and is not registered; make it internal or public",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor GenericStreamRequest = new(
		"XRR003",
		"Stream deserializer not generated",
		"The deserializer of the stream request '{0}' is not generated ({1}); implement IRestStreamDeserializer<T> (or IRestStreamPagedDeserializer<T>) on it",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor SeveralAttributes = new(
		"XRR004",
		"Several REST attributes",
		"'{0}' has several REST attributes ({1}), on it or inherited: none is registered; keep one, or implement IRestAttributeBuilder",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<RequestModel> requests = context.SyntaxProvider
			.CreateSyntaxProvider(
				static (node, _) => IsCandidate(node),
				static (syntaxContext, cancellationToken) => Parse(syntaxContext, cancellationToken))
			.Where(static model => model is not null)
			.Select(static (model, _) => model!)
			.WithTrackingName(TypesStep);

		IncrementalValueProvider<string> assemblyName = context.CompilationProvider
			.Select(static (compilation, _) => compilation.AssemblyName ?? "Assembly");

		context.RegisterSourceOutput(
			requests.Collect().Combine(assemblyName),
			static (sourceContext, input) => Emit(sourceContext, input.Right, input.Left));
	}

	// Every request has a base list: it implements IRestRequest or derives from a request.
	private static bool IsCandidate(SyntaxNode node) =>
		node is ClassDeclarationSyntax { BaseList: not null } or StructDeclarationSyntax { BaseList: not null } or RecordDeclarationSyntax { BaseList: not null };

	private static RequestModel? Parse(GeneratorSyntaxContext context, CancellationToken cancellationToken)
	{
		Compilation compilation = context.SemanticModel.Compilation;

		// Without the contracts (Xpandables.Rests not referenced) nothing is a request; the assembly that declares them
		// registers nothing.
		if (compilation.GetTypeByMetadataName(RequestMetadataName) is not { } requestContract
			|| SymbolEqualityComparer.Default.Equals(requestContract.ContainingAssembly, compilation.Assembly))
		{
			return null;
		}

		if (context.SemanticModel.GetDeclaredSymbol(context.Node, cancellationToken) is not INamedTypeSymbol
			{
				TypeKind: TypeKind.Class or TypeKind.Struct,
				IsAbstract: false,
				IsStatic: false,
			} type
			|| !type.AllInterfaces.Contains(requestContract, SymbolEqualityComparer.Default))
		{
			return null;
		}

		// A partial type is parsed once, from its first declaration the syntax filter passes.
		ImmutableArray<SyntaxReference> declarations = type.DeclaringSyntaxReferences;
		if (declarations.Length > 1
			&& declarations.Select(declaration => declaration.GetSyntax(cancellationToken)).First(IsCandidate) != context.Node)
		{
			return null;
		}

		string display = type.ToDisplayString();
		Location? location = type.Locations.FirstOrDefault();
		if (!Reachability.IsReachable(type, compilation))
		{
			return new RequestModel(display, null, null, null, null, new[] { DiagnosticInfo.Create(InaccessibleRequest, location, display) }.ToEquatableArray());
		}

		// Generic, or nested in a generic type: registered by its unbound definition, which the run time falls back to.
		bool generic = type.IsGenericType;
		string name = generic ? UnboundName(type) : type.ToDisplayString(NameFormat);
		var diagnostics = new List<DiagnosticInfo>();

		string? attribute = null;
		INamedTypeSymbol? builderContract = compilation.GetTypeByMetadataName(BuilderMetadataName);
		if (builderContract is null || !type.AllInterfaces.Contains(builderContract, SymbolEqualityComparer.Default))
		{
			List<AttributeData> found = FindAttributes(type, compilation.GetTypeByMetadataName(AttributeMetadataName));
			if (found.Count > 1)
			{
				diagnostics.Add(DiagnosticInfo.Create(SeveralAttributes, location, display, string.Join(", ", found.Select(data => data.AttributeClass?.Name))));
			}
			else if (found.Count == 1)
			{
				AttributeData data = found[0];
				if (Unreachable(data, compilation) is { } reason)
				{
					diagnostics.Add(DiagnosticInfo.Create(AttributeNotRebuilt, location, display, data.AttributeClass?.ToDisplayString() ?? "?", reason));
				}
				else
				{
					attribute = Construction(data);
				}
			}
		}

		string? stream = StreamResult(type, compilation.GetTypeByMetadataName(StreamMetadataName), compilation, location, display, diagnostics);
		string? paged = StreamResult(type, compilation.GetTypeByMetadataName(PagedMetadataName), compilation, location, display, diagnostics);
		return new RequestModel(display, name, attribute, stream, paged, diagnostics.ToEquatableArray());
	}

	/// <summary>
	/// The element type of the stream contract the type implements, when generated code can name it; otherwise XRR003
	/// (an element type built on a type parameter, or unreachable) and no deserializer.
	/// </summary>
	private static string? StreamResult(
		INamedTypeSymbol type, INamedTypeSymbol? contract, Compilation compilation, Location? location, string display, List<DiagnosticInfo> diagnostics)
	{
		if (contract is null
			|| type.AllInterfaces.FirstOrDefault(implemented => SymbolEqualityComparer.Default.Equals(implemented.OriginalDefinition, contract))
				is not { } implemented)
		{
			return null;
		}

		ITypeSymbol result = implemented.TypeArguments[0];
		string? reason = ContainsTypeParameter(result)
			? "its element type depends on a type parameter"
			: !Reachability.IsReachable(result, compilation)
				? "its element type is not accessible from generated code"
				: null;
		if (reason is null)
		{
			return result.ToDisplayString(NameFormat);
		}

		if (!diagnostics.Any(diagnostic => diagnostic.Descriptor.Id == GenericStreamRequest.Id))
		{
			diagnostics.Add(DiagnosticInfo.Create(GenericStreamRequest, location, display, reason));
		}

		return null;
	}

	private static bool ContainsTypeParameter(ITypeSymbol type) =>
		type switch
		{
			ITypeParameterSymbol => true,
			IArrayTypeSymbol array => ContainsTypeParameter(array.ElementType),
			INamedTypeSymbol named => named.TypeArguments.Any(ContainsTypeParameter)
				|| (named.ContainingType is { } containing && ContainsTypeParameter(containing)),
			_ => false,
		};

	/// <summary><c>global::Ns.Outer&lt;&gt;.Inner&lt;,&gt;</c>: the unbound definition <c>typeof</c> takes.</summary>
	private static string UnboundName(INamedTypeSymbol type)
	{
		string arity = type.TypeParameters.Length == 0 ? string.Empty : "<" + new string(',', type.TypeParameters.Length - 1) + ">";
		string own = SyntaxFacts.GetKeywordKind(type.Name) != SyntaxKind.None ? "@" + type.Name + arity : type.Name + arity;
		if (type.ContainingType is { } containing)
		{
			return UnboundName(containing) + "." + own;
		}

		return type.ContainingNamespace is { IsGlobalNamespace: false } ns
			? "global::" + ns.ToDisplayString() + "." + own
			: "global::" + own;
	}

	/// <summary>Why generated code cannot rebuild the attribute, or <see langword="null"/> when it can.</summary>
	private static string? Unreachable(AttributeData data, Compilation compilation)
	{
		if (data.AttributeClass is not { } attributeClass || !Reachability.IsReachable(attributeClass, compilation))
		{
			return "its type is not accessible";
		}

		if (data.AttributeConstructor is not { } constructor || !Reachability.IsReachable(constructor, compilation))
		{
			return "its constructor is not accessible";
		}

		foreach (TypedConstant constant in data.ConstructorArguments.Concat(data.NamedArguments.Select(argument => argument.Value)))
		{
			if (!ConstantIsReachable(constant, compilation))
			{
				return "an argument names a type that is not accessible";
			}
		}

		foreach (KeyValuePair<string, TypedConstant> argument in data.NamedArguments)
		{
			ISymbol? member = attributeClass.GetMembers(argument.Key).FirstOrDefault()
				?? AllBaseTypes(attributeClass).Select(@base => @base.GetMembers(argument.Key).FirstOrDefault()).FirstOrDefault(found => found is not null);
			if (member is IPropertySymbol { SetMethod: { } setter } ? !Reachability.IsReachable(setter, compilation)
				: member is not null && !Reachability.IsReachable(member, compilation))
			{
				return $"its member '{argument.Key}' is not accessible";
			}
		}

		return null;
	}

	private static IEnumerable<INamedTypeSymbol> AllBaseTypes(INamedTypeSymbol type)
	{
		for (INamedTypeSymbol? current = type.BaseType; current is not null; current = current.BaseType)
		{
			yield return current;
		}
	}

	private static bool ConstantIsReachable(TypedConstant constant, Compilation compilation) =>
		constant.Kind switch
		{
			TypedConstantKind.Array => constant.IsNull || constant.Values.All(value => ConstantIsReachable(value, compilation)),
			TypedConstantKind.Type => constant.Value is not ITypeSymbol type || Reachability.IsReachable(type, compilation),
			TypedConstantKind.Enum => constant.Type is null || Reachability.IsReachable(constant.Type, compilation),
			_ => true,
		};

	private static void Emit(SourceProductionContext context, string assemblyName, ImmutableArray<RequestModel> requests)
	{
		var registrations = new SortedDictionary<string, string>(StringComparer.Ordinal);
		foreach (RequestModel request in requests)
		{
			foreach (DiagnosticInfo diagnostic in request.Diagnostics)
			{
				context.ReportDiagnostic(diagnostic.ToDiagnostic());
			}

			if (request.Name is { } name && !registrations.ContainsKey(name))
			{
				registrations.Add(name, Registration(request));
			}
		}

		if (registrations.Count == 0)
		{
			return;
		}

		var source = new StringBuilder();
		_ = source
			.Append("// <auto-generated/>\r\n")
			.Append("#nullable enable\r\n")
			.Append("\r\n")
			.Append("namespace System.Rests.Generated\r\n")
			.Append("{\r\n")
			.Append("    /// <summary>Registers the REST requests declared in this assembly.</summary>\r\n")
			.Append("    internal static class ").Append(Identifiers.Assembly(assemblyName)).Append("RestRequestRegistrations\r\n")
			.Append("    {\r\n")
			.Append("        [global::System.Runtime.CompilerServices.ModuleInitializer]\r\n")
			.Append("        internal static void Register()\r\n")
			.Append("        {\r\n");
		foreach (string registration in registrations.Values)
		{
			_ = source.Append("            ").Append(registration).Append("\r\n");
		}

		_ = source
			.Append("        }\r\n")
			.Append("    }\r\n")
			.Append("}\r\n");
		context.AddSource("RestRequests.Registrations.g.cs", source.ToString());
	}

	private static string Registration(RequestModel request)
	{
		var text = new StringBuilder("global::System.Rests.RestRequests.Register(new global::System.Rests.RestRequestMetadata(typeof(")
			.Append(request.Name).Append("), ")
			.Append(request.Attribute is null ? "null" : "static () => " + request.Attribute);
		if (request.StreamResult is { } stream)
		{
			_ = text.Append(", typeof(").Append(stream).Append("), static services => ")
				.Append("(services.GetService(typeof(global::System.Rests.IRestStreamDeserializer<").Append(stream)
				.Append(">)) as global::System.Rests.IRestStreamDeserializer) ?? new global::System.Rests.DefaultRestStreamDeserializer<")
				.Append(stream).Append(">()");
		}

		if (request.PagedResult is { } paged)
		{
			_ = text.Append(", pagedResultType: typeof(").Append(paged).Append("), pagedDeserializer: static services => ")
				.Append("(services.GetService(typeof(global::System.Rests.IRestStreamPagedDeserializer<").Append(paged)
				.Append(">)) as global::System.Rests.IRestStreamPagedDeserializer) ?? new global::System.Rests.DefaultRestStreamPagedDeserializer<")
				.Append(paged).Append(">()");
		}

		return text.Append("));").ToString();
	}

	/// <summary>
	/// The attributes deriving from <c>RestAttribute</c> that <c>GetCustomAttributes(inherit: true)</c> returns: those of
	/// the type, then those of each base type whose attribute class is inherited (<c>AttributeUsage.Inherited</c>) and not
	/// already applied lower in the hierarchy.
	/// </summary>
	private static List<AttributeData> FindAttributes(INamedTypeSymbol type, INamedTypeSymbol? restAttribute)
	{
		var found = new List<AttributeData>();
		if (restAttribute is null)
		{
			return found;
		}

		for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
		{
			foreach (AttributeData data in current.GetAttributes())
			{
				if (data.AttributeClass is not { } attributeClass
					|| !DerivesFrom(attributeClass, restAttribute)
					|| (!SymbolEqualityComparer.Default.Equals(current, type) && !IsInherited(attributeClass))
					|| found.Any(existing => SymbolEqualityComparer.Default.Equals(existing.AttributeClass, attributeClass)))
				{
					continue;
				}

				found.Add(data);
			}
		}

		return found;
	}

	private static bool DerivesFrom(INamedTypeSymbol type, INamedTypeSymbol baseType)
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

	/// <summary>The attribute's constructor call and named arguments, as C#.</summary>
	private static string Construction(AttributeData data)
	{
		var text = new StringBuilder("new ").Append(data.AttributeClass!.ToDisplayString(NameFormat)).Append('(')
			.Append(string.Join(", ", data.ConstructorArguments.Select(Literal))).Append(')');
		if (data.NamedArguments.Length > 0)
		{
			_ = text.Append(" { ")
				.Append(string.Join(", ", data.NamedArguments.Select(argument => Identifiers.Member(argument.Key) + " = " + Literal(argument.Value))))
				.Append(" }");
		}

		return text.ToString();
	}

	private static string Literal(TypedConstant constant)
	{
		if (constant.IsNull)
		{
			return constant.Type is null ? "null" : "(" + constant.Type.ToDisplayString(NameFormat) + ")null!";
		}

		return constant.Kind switch
		{
			TypedConstantKind.Array =>
				"new " + constant.Type!.ToDisplayString(NameFormat) + " { " + string.Join(", ", constant.Values.Select(Literal)) + " }",
			TypedConstantKind.Type => "typeof(" + ((ITypeSymbol)constant.Value!).ToDisplayString(NameFormat) + ")",
			TypedConstantKind.Enum => "(" + constant.Type!.ToDisplayString(NameFormat) + ")(" + Number(constant.Value!) + ")",
			_ => constant.Value switch
			{
				string text => SymbolDisplay.FormatLiteral(text, quote: true),
				char character => SymbolDisplay.FormatLiteral(character, quote: true),
				bool flag => flag ? "true" : "false",
				{ } number => "(" + constant.Type!.ToDisplayString(NameFormat) + ")(" + Number(number) + ")",
				_ => "null",
			},
		};
	}

	private static string Number(object value) =>
		value switch
		{
			float single when float.IsNaN(single) => "global::System.Single.NaN",
			float single when float.IsPositiveInfinity(single) => "global::System.Single.PositiveInfinity",
			float single when float.IsNegativeInfinity(single) => "global::System.Single.NegativeInfinity",
			double @double when double.IsNaN(@double) => "global::System.Double.NaN",
			double @double when double.IsPositiveInfinity(@double) => "global::System.Double.PositiveInfinity",
			double @double when double.IsNegativeInfinity(@double) => "global::System.Double.NegativeInfinity",
			float single => single.ToString("G9", CultureInfo.InvariantCulture) + "F",
			double @double => @double.ToString("G17", CultureInfo.InvariantCulture) + "D",
			decimal @decimal => @decimal.ToString(CultureInfo.InvariantCulture) + "M",
			IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
			_ => value.ToString() ?? "0",
		};

	/// <param name="Display">The request's name, for diagnostics.</param>
	/// <param name="Name">The name <c>typeof</c> takes (an unbound definition for a generic request); <see langword="null"/> when not registered.</param>
	/// <param name="Attribute">The attribute's construction, or <see langword="null"/>.</param>
	/// <param name="StreamResult">The element type of a streamed response.</param>
	/// <param name="PagedResult">The element type of a paged, streamed response.</param>
	/// <param name="Diagnostics">The diagnostics to report.</param>
	private sealed record RequestModel(string Display, string? Name, string? Attribute, string? StreamResult, string? PagedResult, EquatableArray<DiagnosticInfo> Diagnostics);
}
