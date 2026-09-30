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
		"The attribute '{1}' of '{0}' is not accessible from generated code and is not registered; make it internal or public, or implement IRestAttributeBuilder",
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
		"Deserializer of a generic stream request not generated",
		"The deserializer of the generic stream request '{0}' is not generated; implement IRestStreamDeserializer<T> (or IRestStreamPagedDeserializer<T>) on it",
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

	private static bool IsCandidate(SyntaxNode node) =>
		node is ClassDeclarationSyntax or StructDeclarationSyntax or RecordDeclarationSyntax;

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

		// A partial type is parsed once, from its first declaration.
		ImmutableArray<SyntaxReference> declarations = type.DeclaringSyntaxReferences;
		if (declarations.Length > 1 && declarations[0].GetSyntax(cancellationToken) != context.Node)
		{
			return null;
		}

		string display = type.ToDisplayString();
		Location? location = type.Locations.FirstOrDefault();
		if (!IsAccessible(type))
		{
			return new RequestModel(display, null, null, null, null, DiagnosticInfo.Create(InaccessibleRequest, location, display));
		}

		bool generic = type.TypeParameters.Length > 0;
		string name = generic ? type.ConstructUnboundGenericType().ToDisplayString(NameFormat) : type.ToDisplayString(NameFormat);
		DiagnosticInfo? diagnostic = null;

		string? attribute = null;
		INamedTypeSymbol? builderContract = compilation.GetTypeByMetadataName(BuilderMetadataName);
		if (builderContract is null || !type.AllInterfaces.Contains(builderContract, SymbolEqualityComparer.Default))
		{
			if (FindAttribute(type, compilation.GetTypeByMetadataName(AttributeMetadataName)) is { } data)
			{
				if (data.AttributeClass is { } attributeClass && IsAccessible(attributeClass))
				{
					attribute = Construction(data);
				}
				else
				{
					diagnostic = DiagnosticInfo.Create(AttributeNotRebuilt, location, display, data.AttributeClass?.ToDisplayString() ?? "?");
				}
			}
		}

		string? stream = ResultOf(type, compilation.GetTypeByMetadataName(StreamMetadataName));
		string? paged = ResultOf(type, compilation.GetTypeByMetadataName(PagedMetadataName));
		if (generic && (stream is not null || paged is not null))
		{
			diagnostic ??= DiagnosticInfo.Create(GenericStreamRequest, location, display);
			stream = null;
			paged = null;
		}

		return new RequestModel(display, name, attribute, stream, paged, diagnostic);
	}

	private static void Emit(SourceProductionContext context, string assemblyName, ImmutableArray<RequestModel> requests)
	{
		var registrations = new SortedDictionary<string, string>(StringComparer.Ordinal);
		foreach (RequestModel request in requests)
		{
			if (request.Diagnostic is { } diagnostic)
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

	/// <summary>The first attribute deriving from <c>RestAttribute</c> on the type, then on each base type.</summary>
	private static AttributeData? FindAttribute(INamedTypeSymbol type, INamedTypeSymbol? restAttribute)
	{
		if (restAttribute is null)
		{
			return null;
		}

		for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
		{
			foreach (AttributeData data in current.GetAttributes())
			{
				for (INamedTypeSymbol? candidate = data.AttributeClass; candidate is not null; candidate = candidate.BaseType)
				{
					if (SymbolEqualityComparer.Default.Equals(candidate, restAttribute))
					{
						return data;
					}
				}
			}
		}

		return null;
	}

	/// <summary>The element type of the stream contract <paramref name="contract"/> the type implements, if any.</summary>
	private static string? ResultOf(INamedTypeSymbol type, INamedTypeSymbol? contract) =>
		contract is null
			? null
			: type.AllInterfaces.FirstOrDefault(implemented => SymbolEqualityComparer.Default.Equals(implemented.OriginalDefinition, contract))
				?.TypeArguments[0].ToDisplayString(NameFormat);

	/// <summary>The attribute's constructor call and named arguments, as C#.</summary>
	private static string Construction(AttributeData data)
	{
		var text = new StringBuilder("new ").Append(data.AttributeClass!.ToDisplayString(NameFormat)).Append('(')
			.Append(string.Join(", ", data.ConstructorArguments.Select(Literal))).Append(')');
		if (data.NamedArguments.Length > 0)
		{
			_ = text.Append(" { ")
				.Append(string.Join(", ", data.NamedArguments.Select(argument => argument.Key + " = " + Literal(argument.Value))))
				.Append(" }");
		}

		return text.ToString();
	}

	private static string Literal(TypedConstant constant)
	{
		if (constant.IsNull)
		{
			return constant.Type is null ? "null" : "(" + constant.Type.ToDisplayString(NameFormat) + ")null";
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
			float single => single.ToString("R", CultureInfo.InvariantCulture) + "F",
			double @double => @double.ToString("R", CultureInfo.InvariantCulture) + "D",
			decimal @decimal => @decimal.ToString(CultureInfo.InvariantCulture) + "M",
			IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
			_ => value.ToString() ?? "0",
		};

	private static bool IsAccessible(INamedTypeSymbol type)
	{
		for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
		{
			if (current.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal))
			{
				return false;
			}
		}

		return true;
	}

	/// <param name="Display">The request's name, for diagnostics.</param>
	/// <param name="Name">The name <c>typeof</c> takes (an unbound definition for a generic request); <see langword="null"/> when not registered.</param>
	/// <param name="Attribute">The attribute's construction, or <see langword="null"/>.</param>
	/// <param name="StreamResult">The element type of a streamed response.</param>
	/// <param name="PagedResult">The element type of a paged, streamed response.</param>
	/// <param name="Diagnostic">A diagnostic to report, if any.</param>
	private sealed record RequestModel(string Display, string? Name, string? Attribute, string? StreamResult, string? PagedResult, DiagnosticInfo? Diagnostic);
}
