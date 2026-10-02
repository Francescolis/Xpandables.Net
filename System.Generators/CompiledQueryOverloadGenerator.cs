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

namespace System.Data;

/// <summary>
/// Emits the compiled-query execution overloads of Xpandables.Data — <c>QueryAsync</c>, <c>QueryFirstOrDefaultAsync</c>,
/// <c>QuerySingleOrDefaultAsync</c> and <c>CountAsync</c> for every <c>CompiledDataQuery</c> arity — into the partial
/// class marked with the internal <c>[GenerateCompiledQueryOverloads]</c>. Only Xpandables.Data carries the marker, so a
/// consumer of the package never gets the overloads twice.
/// </summary>
[Generator]
public sealed partial class CompiledQueryOverloadGenerator : IIncrementalGenerator
{
	private const string MarkerMetadataName = "System.Data.GenerateCompiledQueryOverloadsAttribute";

	/// <summary>The tracking name of the step that turns the marked class into its model.</summary>
	internal const string TargetsStep = "CompiledQueryTargets";

	// Keywords escaped (namespace App.@event, class @class), no global:: prefix.
	private static readonly SymbolDisplayFormat NamespaceFormat =
		SymbolDisplayFormat.FullyQualifiedFormat.WithGlobalNamespaceStyle(SymbolDisplayGlobalNamespaceStyle.Omitted);

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<TargetModel> targets = context.SyntaxProvider.ForAttributeWithMetadataName(
			MarkerMetadataName,
			static (node, _) => node is ClassDeclarationSyntax,
			static (syntaxContext, _) => new TargetModel(
				syntaxContext.TargetSymbol.ContainingNamespace.IsGlobalNamespace ? null : syntaxContext.TargetSymbol.ContainingNamespace.ToDisplayString(NamespaceFormat),
				syntaxContext.TargetSymbol.Name,
				Identifiers.Member(syntaxContext.TargetSymbol.Name),
				SyntaxFacts.GetText(syntaxContext.TargetSymbol.DeclaredAccessibility)))
			.WithTrackingName(TargetsStep);

		context.RegisterSourceOutput(targets, static (sourceContext, target) =>
			sourceContext.AddSource($"{target.Name}.CompiledQueryOverloads.g.cs", GeneratedText.Crlf(Emitter.Emit(target))));
	}

	/// <summary>The partial class the overloads go into.</summary>
	/// <param name="Namespace">Its namespace, keywords escaped.</param>
	/// <param name="Name">Its name, for the hint name.</param>
	/// <param name="Identifier">Its name as an identifier (<c>@class</c>).</param>
	/// <param name="Accessibility">Its accessibility keywords.</param>
	private sealed record TargetModel(string? Namespace, string Name, string Identifier, string Accessibility);
}
