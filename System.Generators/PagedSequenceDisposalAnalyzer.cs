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
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace System.Data;

/// <summary>
/// Reports a paged query sequence whose pagination is read but which is never disposed (XDQ007): the result of
/// <c>IDataRepository&lt;TData&gt;.QueryPagedAsync</c> (Xpandables.Data) or of an Entity Framework Core
/// <c>ToAsyncPagedEnumerable</c> (Xpandables.EntityFramework). Asked before the enumeration, the pagination opens the page's
/// reader and reads its first row, the total included; the reader stays open for the enumeration and holds the connection
/// until the sequence is enumerated or disposed, so the next command on that connection fails (Npgsql, SQL Server without
/// MARS, an ADO.NET scope). Reported: a local read with <c>GetPaginationAsync</c> and otherwise neither disposed
/// (<c>await using</c>, <c>DisposeAsync</c>), enumerated (<c>await foreach</c>) nor handed on (an argument, a return, an
/// assignment, a lambda); and <c>GetPaginationAsync</c> called on the call itself, whose sequence is then lost.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PagedSequenceDisposalAnalyzer : DiagnosticAnalyzer
{
	private const string PagedMetadataName = "System.Collections.Generic.IAsyncPagedEnumerable`1";
	private const string RepositoryMetadataName = "System.Data.IDataRepository`1";
	private const string EntityFrameworkMetadataName = "Microsoft.EntityFrameworkCore.AsyncPagedQueryableExtensions";

	private static readonly DiagnosticDescriptor _notDisposed = new(
		"XDQ007",
		"Paged sequence whose pagination is read is not disposed",
		"The paged sequence {0} reads its pagination but is neither enumerated, disposed nor handed on: the pagination opens the page's reader, which holds the connection until the sequence is enumerated or disposed. Declare it with 'await using'.",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true,
		description: "The pagination of a QueryPagedAsync or EF Core ToAsyncPagedEnumerable sequence, asked before the enumeration, reads the page's first row with its total and keeps the reader open for the enumeration. Like any read in progress, it holds the connection until the sequence is enumerated or disposed: dispose it (await using) when only its pagination is read.");

	/// <inheritdoc/>
	public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [_notDisposed];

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
			INamedTypeSymbol? paged = start.Compilation.GetTypeByMetadataName(PagedMetadataName);
			INamedTypeSymbol? repository = start.Compilation.GetTypeByMetadataName(RepositoryMetadataName);
			INamedTypeSymbol? entityFramework = start.Compilation.GetTypeByMetadataName(EntityFrameworkMetadataName);
			if (paged is null || (repository is null && entityFramework is null))
			{
				return;
			}

			var sources = new Sources(paged, repository, entityFramework);
			start.RegisterOperationBlockStartAction(block =>
			{
				var sequences = new List<ILocalSymbol>();
				var references = new List<ILocalReferenceOperation>();
				var paginations = new List<IInvocationOperation>();

				block.RegisterOperationAction(
					operation =>
					{
						var declarator = (IVariableDeclaratorOperation)operation.Operation;
						if (declarator.Initializer?.Value is { } value && sources.IsSource(Unwrap(value)))
						{
							lock (sequences)
							{
								sequences.Add(declarator.Symbol);
							}
						}
					},
					OperationKind.VariableDeclarator);

				block.RegisterOperationAction(
					operation =>
					{
						lock (references)
						{
							references.Add((ILocalReferenceOperation)operation.Operation);
						}
					},
					OperationKind.LocalReference);

				block.RegisterOperationAction(
					operation =>
					{
						var invocation = (IInvocationOperation)operation.Operation;
						if (sources.IsPaginationRead(invocation))
						{
							lock (paginations)
							{
								paginations.Add(invocation);
							}
						}
					},
					OperationKind.Invocation);

				block.RegisterOperationBlockEndAction(end => Report(end, sources, sequences, references, paginations));
			});
		});
	}

	private static void Report(
		OperationBlockAnalysisContext context,
		Sources sources,
		List<ILocalSymbol> sequences,
		List<ILocalReferenceOperation> references,
		List<IInvocationOperation> paginations)
	{
		// GetPaginationAsync on the call itself: the sequence is lost, its reader never closed.
		foreach (IInvocationOperation pagination in paginations)
		{
			if (pagination.Instance is { } instance && Unwrap(instance) is IInvocationOperation source && sources.IsSource(source))
			{
				context.ReportDiagnostic(Diagnostic.Create(_notDisposed, pagination.Syntax.GetLocation(), source.TargetMethod.Name + "(...)"));
			}
		}

		foreach (ILocalSymbol sequence in sequences)
		{
			if (sequence.IsUsing)
			{
				continue;
			}

			bool readsPagination = false;
			bool released = false;
			foreach (ILocalReferenceOperation reference in references)
			{
				if (!SymbolEqualityComparer.Default.Equals(reference.Local, sequence))
				{
					continue;
				}

				switch (Use(reference))
				{
					case Usage.ReadsPagination:
						readsPagination = true;
						break;
					case Usage.Releases:
						released = true;
						break;
				}
			}

			if (readsPagination && !released)
			{
				Location location = sequence.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(context.CancellationToken).GetLocation()
					?? Location.None;
				context.ReportDiagnostic(Diagnostic.Create(_notDisposed, location, "'" + sequence.Name + "'"));
			}
		}
	}

	private enum Usage
	{
		Neutral,
		ReadsPagination,
		Releases,
	}

	// What a reference does with the sequence: reads its pagination, or releases it (disposes it, enumerates it, hands it
	// on: an argument, a return, an assignment, a capture). A reference inside a lambda is a capture.
	private static Usage Use(ILocalReferenceOperation reference)
	{
		IOperation? parent = reference.Parent;
		while (parent is IConversionOperation or IParenthesizedOperation)
		{
			parent = parent.Parent;
		}

		for (IOperation? ancestor = reference.Parent; ancestor is not null; ancestor = ancestor.Parent)
		{
			if (ancestor is IAnonymousFunctionOperation or ILocalFunctionOperation)
			{
				return Usage.Releases;
			}
		}

		return parent switch
		{
			IInvocationOperation { TargetMethod.Name: "GetPaginationAsync" } invocation
				when invocation.Instance is not null && IsInstance(invocation.Instance, reference) => Usage.ReadsPagination,
			IInvocationOperation { TargetMethod.Name: "WithStrategy" } => Usage.Neutral,
			IInvocationOperation => Usage.Releases,
			IForEachLoopOperation => Usage.Releases,
			IReturnOperation or IArgumentOperation or IObjectCreationOperation or IUsingOperation => Usage.Releases,
			ISimpleAssignmentOperation assignment when IsInstance(assignment.Value, reference) => Usage.Releases,
			IPropertyReferenceOperation or IConditionalAccessOperation => Usage.Neutral,
			_ => Usage.Releases,
		};
	}

	private static bool IsInstance(IOperation operation, IOperation reference) =>
		ReferenceEquals(Unwrap(operation), reference);

	private static IOperation Unwrap(IOperation operation)
	{
		while (operation is IConversionOperation { Operand: { } operand })
		{
			operation = operand;
		}

		while (operation is IParenthesizedOperation { Operand: { } inner })
		{
			operation = inner;
		}

		return operation;
	}

	private sealed class Sources(INamedTypeSymbol paged, INamedTypeSymbol? repository, INamedTypeSymbol? entityFramework)
	{
		// QueryPagedAsync of an IDataRepository<TData> (or a type implementing it), or EF Core's ToAsyncPagedEnumerable.
		public bool IsSource(IOperation operation) =>
			operation is IInvocationOperation { TargetMethod: { } method }
			&& method.ReturnType is INamedTypeSymbol returned
			&& SymbolEqualityComparer.Default.Equals(returned.OriginalDefinition, paged)
			&& ((method.Name == "QueryPagedAsync" && repository is not null && IsRepository(method.ContainingType))
				|| (method.Name == "ToAsyncPagedEnumerable" && entityFramework is not null
					&& SymbolEqualityComparer.Default.Equals(method.ContainingType, entityFramework)));

		public bool IsPaginationRead(IInvocationOperation invocation) =>
			invocation.TargetMethod.Name == "GetPaginationAsync"
			&& invocation.Instance?.Type is INamedTypeSymbol type
			&& (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, paged)
				|| type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, paged)));

		private bool IsRepository(INamedTypeSymbol? type) =>
			type is not null
			&& (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, repository)
				|| type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, repository)));
	}
}
