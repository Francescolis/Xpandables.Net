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

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace System.Data;

/// <summary>
/// Reports a call to a <c>System.Data.DataQueryBuilder&lt;TData&gt;</c> method whose result is dropped (XDQ004). The builder
/// is immutable: <c>query.Where(...);</c> changes nothing, so a filter meant to apply — a tenant, an authorization rule —
/// silently does not. Assigning the result (<c>query = query.Where(...)</c>) or discarding it explicitly (<c>_ = …</c>)
/// is not reported. Nothing is analyzed in a compilation that does not reference Xpandables.Data.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DataQueryBuilderResultAnalyzer : DiagnosticAnalyzer
{
	private const string BuilderMetadataName = "System.Data.DataQueryBuilder`1";

	private static readonly DiagnosticDescriptor _droppedResult = new(
		"XDQ004",
		"DataQueryBuilder result is discarded",
		"The result of DataQueryBuilder.{0} is discarded: the builder is immutable, so this call changes nothing. Assign it (query = query.{0}(...)).",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true,
		description: "DataQueryBuilder<TData> returns a new builder from every method and leaves the one it was called on unchanged.");

	/// <inheritdoc/>
	public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [_droppedResult];

	/// <inheritdoc/>
	public override void Initialize(AnalysisContext context)
	{
		if (context is null)
		{
			throw new ArgumentNullException(nameof(context));
		}

		context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
		context.EnableConcurrentExecution();
		context.RegisterCompilationStartAction(static start =>
		{
			INamedTypeSymbol? builder = start.Compilation.GetTypeByMetadataName(BuilderMetadataName);
			if (builder is null)
			{
				return;
			}

			start.RegisterOperationAction(
				operation => Analyze(operation, builder),
				OperationKind.ExpressionStatement);
		});
	}

	private static void Analyze(OperationAnalysisContext context, INamedTypeSymbol builder)
	{
		if (context.Operation is not IExpressionStatementOperation { Operation: IInvocationOperation invocation }
			|| !SymbolEqualityComparer.Default.Equals(invocation.TargetMethod.ContainingType?.OriginalDefinition, builder)
			|| invocation.Type is not INamedTypeSymbol returned
			|| !SymbolEqualityComparer.Default.Equals(returned.OriginalDefinition, builder))
		{
			return;
		}

		context.ReportDiagnostic(Diagnostic.Create(_droppedResult, invocation.Syntax.GetLocation(), invocation.TargetMethod.Name));
	}
}
