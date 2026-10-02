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
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace System.Linq;

/// <summary>
/// Writes the paged counterpart of every <c>System.Linq.AsyncEnumerable</c> operator that has no hand-written
/// overload in Xpandables.AsyncPaged: the BCL signature with <c>IAsyncPagedEnumerable&lt;T&gt;</c> (or
/// <c>IOrderedAsyncPagedEnumerable&lt;T&gt;</c>) as receiver and return type, forwarding to the BCL through
/// <c>System.Linq.PagedOperators.Wrap</c> / <c>WrapOrdered</c>.
/// </summary>
/// <remarks>
/// Registered, and gated on <c>[OwnsPagedOperators]</c> in the compilation's own source: it runs when System.AsyncPaged
/// builds (which references it build-time only) and generates nothing, and reports nothing, in any other compilation.
/// Operators are routed to the class that names them in an <c>[OwnsPagedOperators]</c> attribute; a hand-written
/// overload with the same CLR signature always wins. The public-API snapshot of System.AsyncPaged pins the result.
/// </remarks>
[Generator]
public sealed partial class PagedOperatorGenerator : IIncrementalGenerator
{
	/// <summary>The tracking name of the step that finds the classes owning paged operators.</summary>
	internal const string OwnersStep = "PagedOperatorOwners";

	/// <summary>The tracking name of the step that plans the operators to generate.</summary>
	internal const string PlanStep = "PagedOperatorPlan";

	private const string OwnerAttributeMetadataName = "System.Linq.OwnsPagedOperatorsAttribute";

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		// Gated on the owner attribute in this compilation's own source: only System.AsyncPaged declares it (internal,
		// [Conditional]), so a compilation that merely references System.AsyncPaged — or none at all — generates nothing
		// and reports nothing.
		IncrementalValueProvider<ImmutableArray<bool>> owners = context.SyntaxProvider
			.ForAttributeWithMetadataName(
				OwnerAttributeMetadataName,
				static (node, _) => node is ClassDeclarationSyntax,
				static (_, _) => true)
			.WithTrackingName(OwnersStep)
			.Collect();

		IncrementalValueProvider<GenerationPlan> plan = owners
			.Combine(context.CompilationProvider)
			.Select(static (input, cancellationToken) => input.Left.IsEmpty
				? GenerationPlan.Empty
				: Parser.Parse(input.Right, cancellationToken))
			.WithTrackingName(PlanStep);

		context.RegisterSourceOutput(plan, static (spc, generationPlan) => Emitter.Emit(spc, generationPlan));
	}
}
