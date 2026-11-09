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
using System.Composition;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace System.Data;

/// <summary>
/// "Assign the result" for XDQ004: <c>query.Where(...);</c> becomes <c>query = query.Where(...);</c>, the receiver at the root
/// of the chain taking the builder back. Offered only when that receiver is a local, a field, a property with a setter or a
/// <c>ref</c>/<c>out</c> parameter of the builder's type: assigning a by-value parameter would compile and still lose the
/// call, the caller keeping its own builder (return the builder instead).
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(DataQueryBuilderResultCodeFix))]
[Shared]
public sealed class DataQueryBuilderResultCodeFix : CodeFixProvider
{
	private const string Title = "Assign the result";

	/// <inheritdoc/>
	public override ImmutableArray<string> FixableDiagnosticIds { get; } = ["XDQ004"];

	/// <inheritdoc/>
	public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

	/// <inheritdoc/>
	public override async Task RegisterCodeFixesAsync(CodeFixContext context)
	{
		SyntaxNode? root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
		SemanticModel? model = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
		if (root is null || model is null)
		{
			return;
		}

		// The dropped expression: a statement's, or an expression-bodied member's.
		ExpressionSyntax? dropped = root.FindNode(context.Span, getInnermostNodeForTie: true).AncestorsAndSelf()
			.TakeWhile(static node => node is not AnonymousFunctionExpressionSyntax)
			.Select(static node => node switch
			{
				ExpressionStatementSyntax statement => statement.Expression,
				ArrowExpressionClauseSyntax arrow => arrow.Expression,
				_ => null,
			})
			.FirstOrDefault(static expression => expression is not null);

		// The diagnostic ends where the dropped expression ends: anything else (a call inside a lambda) is not this statement.
		if (dropped is null || dropped.Span.End != context.Span.End || Target(dropped) is not { } target || !IsAssignable(model, target, dropped, context.CancellationToken))
		{
			return;
		}

		context.RegisterCodeFix(
			CodeAction.Create(Title, _ => Task.FromResult(Assign(context.Document, root, dropped, target)), equivalenceKey: Title),
			context.Diagnostics);
	}

	// The receiver at the root of the call chain: query.Where(a).Take(3) → query; query?.Where(a) → query.
	private static ExpressionSyntax? Target(ExpressionSyntax expression)
	{
		ExpressionSyntax current = expression;
		while (true)
		{
			switch (current)
			{
				case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access }:
					current = access.Expression;
					break;
				case ConditionalAccessExpressionSyntax conditional:
					current = conditional.Expression;
					break;
				case IdentifierNameSyntax:
				case MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax or IdentifierNameSyntax }:
					return current;
				default:
					return null;
			}
		}
	}

	private static bool IsAssignable(SemanticModel model, ExpressionSyntax target, ExpressionSyntax dropped, CancellationToken cancellationToken)
	{
		ISymbol? symbol = model.GetSymbolInfo(target, cancellationToken).Symbol;
		ITypeSymbol? targetType = symbol switch
		{
			ILocalSymbol { IsConst: false, IsUsing: false, IsForEach: false, IsFixed: false, RefKind: RefKind.None or RefKind.Ref } local => local.Type,
			IParameterSymbol { RefKind: RefKind.Ref or RefKind.Out } parameter => parameter.Type,
			IFieldSymbol { IsReadOnly: false, IsConst: false } field => field.Type,
			IPropertySymbol { SetMethod: { IsInitOnly: false } } property => property.Type,
			_ => null,
		};

		INamedTypeSymbol? within = model.GetEnclosingSymbol(dropped.SpanStart, cancellationToken)?.ContainingType;
		ITypeSymbol? throughType = target is MemberAccessExpressionSyntax receiver ? model.GetTypeInfo(receiver.Expression, cancellationToken).Type : null;

		if (within is null)
		{
			return false;
		}

		// A setter is reached through its receiver: a protected one is not accessible through a base-typed receiver (CS1540).
		if (targetType is not null
			&& symbol is IPropertySymbol { SetMethod: { } setter }
			&& !model.Compilation.IsSymbolAccessibleWithin(setter, within, setter.IsStatic ? null : throughType))
		{
			return false;
		}

		// A bare field or property of a struct is assigned on the copy `this` refers to, and fails in a readonly context (CS1648).
		if (targetType is not null && target is IdentifierNameSyntax && symbol is (IFieldSymbol or IPropertySymbol) and { IsStatic: false } && within.IsValueType)
		{
			return false;
		}

		// A member of a receiver that is not known to be a class (s.Query, this.Query in a struct, a type parameter that may be a struct) is assigned on a copy or in a readonly context.
		if (targetType is null
			|| (target is MemberAccessExpressionSyntax access && !symbol!.IsStatic && model.GetTypeInfo(access.Expression, cancellationToken).Type?.IsReferenceType != true))
		{
			return false;
		}

		// A result that may be null (query?.Where(...), an extension returning DataQueryBuilder<T>?) onto a non-nullable target warns (CS8600/CS8601).
		TypeInfo info = model.GetTypeInfo(dropped, cancellationToken);
		if (targetType.NullableAnnotation == NullableAnnotation.NotAnnotated
			&& (info.Nullability.FlowState == NullableFlowState.MaybeNull || info.ConvertedNullability.Annotation == NullableAnnotation.Annotated))
		{
			return false;
		}

		ITypeSymbol? resultType = info.Type;
		return resultType is not null
			&& SymbolEqualityComparer.Default.Equals(targetType.WithNullableAnnotation(NullableAnnotation.None), resultType.WithNullableAnnotation(NullableAnnotation.None));
	}

	private static Document Assign(Document document, SyntaxNode root, ExpressionSyntax dropped, ExpressionSyntax target)
	{
		AssignmentExpressionSyntax assignment = SyntaxFactory.AssignmentExpression(
				SyntaxKind.SimpleAssignmentExpression,
				target.WithoutTrivia(),
				SyntaxFactory.Token(SyntaxFactory.TriviaList(SyntaxFactory.Space), SyntaxKind.EqualsToken, SyntaxFactory.TriviaList(SyntaxFactory.Space)),
				dropped.WithoutLeadingTrivia())
			.WithLeadingTrivia(dropped.GetLeadingTrivia());

		return document.WithSyntaxRoot(root.ReplaceNode(dropped, assignment));
	}
}
