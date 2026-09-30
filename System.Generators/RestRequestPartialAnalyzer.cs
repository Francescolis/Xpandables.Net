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

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace System.Rests;

/// <summary>
/// Reports, while the code is written and at build, a REST request the <see cref="RestRequestGenerator"/> must complete
/// that is not declared <c>partial</c>, or is nested in a type that is not (XRR005). The "Make partial" code fix of
/// Xpandables.Generators.CodeFixes adds the modifier. Nothing is analyzed in a compilation that does not reference
/// Xpandables.Rests.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RestRequestPartialAnalyzer : DiagnosticAnalyzer
{
	/// <inheritdoc/>
	public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [RestRequestShape.NotPartial];

	/// <inheritdoc/>
	public override void Initialize(AnalysisContext context)
	{
		if (context is null)
		{
			throw new ArgumentNullException(nameof(context));
		}

		// Requests written by a client code generator are completed too, so they are checked too; the generator's own
		// partial declarations are partial.
		context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
		context.EnableConcurrentExecution();
		context.RegisterCompilationStartAction(static start =>
		{
			if (RestContracts.From(start.Compilation) is not { } contracts)
			{
				return;
			}

			start.RegisterSymbolAction(symbol => Analyze(symbol, contracts), SymbolKind.NamedType);
		});
	}

	private static void Analyze(SymbolAnalysisContext context, RestContracts contracts)
	{
		if (context.Symbol is not INamedTypeSymbol type
			|| Reachability.IsFileLocal(type)
			|| RestRequestShape.NotPartialIn(type, context.CancellationToken) is not { } notPartial
			|| RestRequestShape.Of(type, context.Compilation, contracts) is not { NeedsGeneration: true } shape)
		{
			return;
		}

		context.ReportDiagnostic(Diagnostic.Create(
			RestRequestShape.NotPartial, type.Locations.FirstOrDefault(), type.ToDisplayString(), shape.Summary(), notPartial.ToDisplayString()));
	}
}
