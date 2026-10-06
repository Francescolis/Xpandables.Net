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
using System.Globalization;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace System.Rests;

/// <summary>
/// Completes the REST requests of an assembly so that the Xpandables.Rests runtime reads nothing by reflection: a partial
/// declaration of each request implements <c>IRestAttributeBuilder</c>, whose <c>Build</c> returns the request's
/// <c>[Rest…]</c> attribute rebuilt as code, and adds the deserializer interface of a streamed or paged response
/// (<c>IRestStreamDeserializer&lt;T&gt;</c>, <c>IRestStreamPagedDeserializer&lt;T&gt;</c>), whose default members do the work.
/// </summary>
/// <remarks>
/// <para>Which requests are completed, and with what, is <see cref="RestRequestShape"/>'s decision. A request that is not
/// <c>partial</c> (or is nested in a type that is not) is left alone: the XRR005 analyzer reports it. A hand-written
/// <c>Build</c> or deserializer is never replaced.</para>
/// <para>Nothing is generated without the <c>System.Rests</c> contracts, nor in the assembly that declares them.</para>
/// </remarks>
[Generator]
public sealed class RestRequestGenerator : IIncrementalGenerator
{
	/// <summary>The tracking name of the step that turns one type declaration into its model.</summary>
	internal const string TypesStep = "RestRequestTypes";

	private static readonly SymbolDisplayFormat NameFormat = SymbolDisplayFormat.FullyQualifiedFormat;

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<RequestModel> requests = context.SyntaxProvider
			.CreateSyntaxProvider(
				static (node, _) => IsCandidate(node),
				static (syntaxContext, cancellationToken) => Parse(syntaxContext, cancellationToken))
			.WhereNotNull()
			.WithTrackingName(TypesStep);

		context.RegisterSourceOutput(requests, static (sourceContext, request) => Emit(sourceContext, request));
	}

	// Every request has a base list: it implements IRestRequest or derives from a request.
	private static bool IsCandidate(SyntaxNode node) =>
		node is ClassDeclarationSyntax { BaseList: not null } or StructDeclarationSyntax { BaseList: not null } or RecordDeclarationSyntax { BaseList: not null };

	private static RequestModel? Parse(GeneratorSyntaxContext context, CancellationToken cancellationToken)
	{
		Compilation compilation = context.SemanticModel.Compilation;
		if (RestContracts.From(compilation) is not { } contracts
			|| context.SemanticModel.GetDeclaredSymbol(context.Node, cancellationToken) is not INamedTypeSymbol type)
		{
			return null;
		}

		if (!Pipeline.IsFirstCandidate(type, context.Node, IsCandidate, cancellationToken)
			|| RestRequestShape.Of(type, compilation, contracts) is not { } shape)
		{
			return null;
		}

		var diagnostics = new List<DiagnosticInfo>(shape.Problems);
		if (!shape.NeedsGeneration)
		{
			return diagnostics.Count == 0 ? null : new RequestModel(diagnostics.ToEquatableArray(), null);
		}

		if (Reachability.IsFileLocal(type))
		{
			diagnostics.Add(DiagnosticInfo.Create(RestRequestShape.FileLocalRequest, type.Locations.FirstOrDefault(), type.ToDisplayString()));
			return new RequestModel(diagnostics.ToEquatableArray(), null);
		}

		// Not partial: XRR005 (the analyzer) says so; generating would only add compiler errors.
		if (RestRequestShape.NotPartialIn(type, cancellationToken) is not null)
		{
			return diagnostics.Count == 0 ? null : new RequestModel(diagnostics.ToEquatableArray(), null);
		}

		return new RequestModel(diagnostics.ToEquatableArray(), Source(type, shape, compilation));
	}

	/// <summary>The partial declaration completing <paramref name="type"/>, nested in partial declarations of its containers.</summary>
	private static GeneratedFile Source(INamedTypeSymbol type, RestRequestShape shape, Compilation compilation)
	{
		var chain = new List<INamedTypeSymbol>();
		for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
		{
			chain.Insert(0, current);
		}

		string? ns = Identifiers.Namespace(type.ContainingNamespace);
		var text = new StringBuilder()
			.Append(GeneratedText.Header(SuppressedWarnings(shape.Attribute)))
			.Append("\r\n");
		string indent = string.Empty;
		if (ns is not null)
		{
			_ = text.Append("namespace ").Append(ns).Append("\r\n{\r\n");
			indent = "    ";
		}

		foreach (INamedTypeSymbol container in chain.Take(chain.Count - 1))
		{
			_ = text.Append(indent).Append(Header(container)).Append("\r\n").Append(indent).Append("{\r\n");
			indent += "    ";
		}

		_ = text.Append(indent).Append(Header(type)).Append(" : ").Append(string.Join(", ", shape.Interfaces(NameFormat))).Append("\r\n")
			.Append(indent).Append("{\r\n");
		if (shape.Attribute is { } attribute)
		{
			// One immutable instance per request type: Build allocates neither the attribute nor its array arguments on
			// a send.
			_ = text
				.Append(indent).Append("    ").Append(GeneratedText.GeneratedCodeAttribute).Append("\r\n")
				.Append(indent).Append("    private static readonly global::System.Rests.RestAttribute __XpandablesRestAttribute =\r\n")
				.Append(indent).Append("        ").Append(TypedConstants.Construction(attribute, compilation, type)).Append(";\r\n")
				.Append("\r\n")
				.Append(indent).Append("    ").Append(GeneratedText.GeneratedCodeAttribute).Append("\r\n")
				.Append(indent).Append("    global::System.Rests.RestAttribute global::System.Rests.IRestAttributeBuilder.Build(global::System.IServiceProvider serviceProvider) =>\r\n")
				.Append(indent).Append("        __XpandablesRestAttribute;\r\n");
		}

		_ = text.Append(indent).Append("}\r\n");
		for (int level = chain.Count - 2; level >= 0; level--)
		{
			indent = indent.Substring(4);
			_ = text.Append(indent).Append("}\r\n");
		}

		if (ns is not null)
		{
			_ = text.Append("}\r\n");
		}

		// Namespace segments joined by '.', types by '+': App.Outer+Inner and a namespace App.Outer holding Inner differ.
		string hint = (ns is null ? string.Empty : string.Join(".", ns.Split('.').Select(Identifiers.Safe)) + ".")
			+ string.Join("+", chain.Select(container => Identifiers.Safe(container.MetadataName)))
			+ "." + StableHash(type.ToDisplayString(NameFormat)) + ".Rest.g.cs";
		return new GeneratedFile(hint, text.ToString());
	}

	/// <summary>
	/// The warnings the generated rebuild of the attribute would raise although the user applied the attribute
	/// knowingly: obsolete members (reported where the attribute is written) and experimental ones.
	/// </summary>
	private static IEnumerable<string> SuppressedWarnings(AttributeData? attribute)
	{
		yield return "CS0612";
		yield return "CS0618";
		if (attribute?.AttributeClass is not { } attributeClass)
		{
			yield break;
		}

		var members = new List<ISymbol> { attributeClass };
		if (attribute.AttributeConstructor is { } constructor)
		{
			members.Add(constructor);
		}

		foreach (KeyValuePair<string, TypedConstant> argument in attribute.NamedArguments)
		{
			for (INamedTypeSymbol? current = attributeClass; current is not null; current = current.BaseType)
			{
				if (current.GetMembers(argument.Key).FirstOrDefault() is { } member)
				{
					members.Add(member);
					break;
				}
			}
		}

		foreach (string id in members
			.SelectMany(member => member.GetAttributes())
			.Where(static data => Symbols.IsNamed(data.AttributeClass, "System.Diagnostics.CodeAnalysis.ExperimentalAttribute"))
			.Select(data => data.ConstructorArguments.FirstOrDefault().Value as string)
			.OfType<string>()
			.Distinct(StringComparer.Ordinal))
		{
			yield return id;
		}
	}

	/// <summary>FNV-1a of <paramref name="name"/>, in hexadecimal: tells apart names that differ only by case.</summary>
	private static string StableHash(string name)
	{
		uint hash = 2166136261;
		foreach (char character in name)
		{
			hash = unchecked((hash ^ character) * 16777619);
		}

		return hash.ToString("x8", CultureInfo.InvariantCulture);
	}

	/// <summary><c>readonly partial record struct Name&lt;T&gt;</c>: the modifiers every part must repeat, then the name.</summary>
	private static string Header(INamedTypeSymbol type)
	{
		string keyword = type.TypeKind switch
		{
			TypeKind.Struct => type.IsRecord ? "record struct" : "struct",
			TypeKind.Interface => "interface",
			_ => type.IsRecord ? "record" : "class",
		};
		string modifiers = (type.TypeKind == TypeKind.Struct && type.IsReadOnly ? "readonly " : string.Empty)
			+ (type.IsRefLikeType ? "ref " : string.Empty);
		string parameters = type.TypeParameters.Length == 0
			? string.Empty
			: "<" + string.Join(", ", type.TypeParameters.Select(parameter => Identifiers.Member(parameter.Name))) + ">";
		return modifiers + "partial " + keyword + " " + Identifiers.Member(type.Name) + parameters;
	}

	private static void Emit(SourceProductionContext context, RequestModel request)
	{
		foreach (DiagnosticInfo diagnostic in request.Diagnostics)
		{
			context.ReportDiagnostic(diagnostic.ToDiagnostic());
		}

		if (request.File is { } file)
		{
			context.AddSource(file.HintName, GeneratedText.Crlf(file.Source));
		}
	}

	/// <param name="HintName">The generated file's name.</param>
	/// <param name="Source">Its text.</param>
	private sealed record GeneratedFile(string HintName, string Source);

	/// <param name="Diagnostics">The diagnostics to report.</param>
	/// <param name="File">The partial declaration completing the request, or <see langword="null"/>.</param>
	private sealed record RequestModel(EquatableArray<DiagnosticInfo> Diagnostics, GeneratedFile? File);
}
