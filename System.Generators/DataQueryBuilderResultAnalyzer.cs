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
/// Reports a dropped <c>System.Data.DataQueryBuilder&lt;TData&gt;</c> (XDQ004): a call whose result is a builder and is not
/// used. The builder is immutable, so <c>query.Where(...);</c> — or an extension or helper returning the builder,
/// <c>query.Paged(2);</c> — changes nothing, and a filter meant to apply (a tenant, an authorization rule, a page) silently
/// does not. A task of the builder dropped (<c>Helper(query);</c>, <c>await Helper(query);</c>, <c>await pending;</c>) loses it the same way. Assigning the result (<c>query = query.Where(...)</c>, <c>query = await Helper(query)</c>) or discarding it explicitly (<c>_ = …</c>) is not
/// reported. Nothing is analyzed in a compilation that does not reference Xpandables.Data.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DataQueryBuilderResultAnalyzer : DiagnosticAnalyzer
{
	private const string BuilderMetadataName = "System.Data.DataQueryBuilder`1";

	private static readonly DiagnosticDescriptor _droppedResult = new(
		"XDQ004",
		"DataQueryBuilder result is discarded",
		"The DataQueryBuilder returned by {0} is discarded: the builder is immutable, so this call changes nothing. Assign the builder it returns (query = query.Where(...); query = Helper(query); query = await HelperAsync(query)).",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true,
		description: "DataQueryBuilder<TData> returns a new builder from every method and leaves the one it was called on unchanged: a call whose builder is dropped — a builder method, an extension or a helper returning the builder, awaited or not — has no effect: assign the builder it returns (query = await HelperAsync(query) for a task).");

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
		if (context.Operation is not IExpressionStatementOperation statement)
		{
			return;
		}

		// query?.Where(...), holder?.Query?.Where(...): the statement is the conditional access, the call is what it does when the receiver is not null.
		IOperation operation = statement.Operation;
		while (operation is IConditionalAccessOperation conditional)
		{
			operation = conditional.WhenNotNull;
		}

		if (operation is IAwaitOperation awaited)
		{
			// await Helper(query); / await Helper(query).ConfigureAwait(false);: the awaited result is the builder.
			if (IsBuilder(awaited.Type, builder))
			{
				context.ReportDiagnostic(Diagnostic.Create(_droppedResult, awaited.Syntax.GetLocation(), AwaitedName(awaited.Operation)));
			}

			return;
		}

		// Helper(query); returning Task<DataQueryBuilder<T>> or ValueTask<DataQueryBuilder<T>>, or Helper(query).ConfigureAwait(false);: the builder is lost with the task.
		if (operation is not IInvocationOperation invocation
			|| invocation.Type is not INamedTypeSymbol returned
			|| !(IsBuilder(returned, builder) || IsTaskOfBuilder(returned, builder)))
		{
			return;
		}

		context.ReportDiagnostic(Diagnostic.Create(_droppedResult, invocation.Syntax.GetLocation(), AwaitedName(invocation)));
	}

	private static bool IsBuilder(ITypeSymbol? type, INamedTypeSymbol builder)
		=> type is INamedTypeSymbol named && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, builder);

	private static bool IsTaskOfBuilder(INamedTypeSymbol type, INamedTypeSymbol builder)
		=> (type is { Arity: 1, Name: "Task" or "ValueTask", ContainingNamespace: { Name: "Tasks", ContainingNamespace: { Name: "Threading", ContainingNamespace.Name: "System" } } }
			|| type is { Arity: 1, Name: "ConfiguredTaskAwaitable" or "ConfiguredValueTaskAwaitable", ContainingNamespace: { Name: "CompilerServices", ContainingNamespace: { Name: "Runtime", ContainingNamespace.Name: "System" } } })
			&& IsBuilder(type.TypeArguments[0], builder);

	// The method awaited, skipping a trailing ConfigureAwait.
	private static string AwaitedName(IOperation awaited)
	{
		if (awaited is IInvocationOperation { TargetMethod.Name: "ConfigureAwait", Instance: { } inner })
		{
			awaited = inner;
		}

		return awaited is IInvocationOperation invocation ? invocation.TargetMethod.Name : "the awaited call";
	}
}
