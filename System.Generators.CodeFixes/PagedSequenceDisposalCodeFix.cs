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
/// "Declare with 'await using'" for XDQ007: <c>var page = repository.QueryPagedAsync(query);</c> becomes
/// <c>await using var page = repository.QueryPagedAsync(query);</c>, so the sequence, and the reader its pagination opened,
/// is released at the end of the scope. Offered for a local declaration of one variable, in an async method, lambda or local
/// function (where <c>await</c> is allowed).
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(PagedSequenceDisposalCodeFix))]
[Shared]
public sealed class PagedSequenceDisposalCodeFix : CodeFixProvider
{
	private const string Title = "Declare with 'await using'";

	/// <inheritdoc/>
	public override ImmutableArray<string> FixableDiagnosticIds { get; } = ["XDQ007"];

	/// <inheritdoc/>
	public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

	/// <inheritdoc/>
	public override async Task RegisterCodeFixesAsync(CodeFixContext context)
	{
		SyntaxNode? root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
		if (root is null)
		{
			return;
		}

		// The diagnostic is on the variable's declarator: its statement declares that one variable, without using.
		if (root.FindNode(context.Span, getInnermostNodeForTie: true) is not VariableDeclaratorSyntax declarator
			|| declarator.Parent is not VariableDeclarationSyntax { Variables.Count: 1, Parent: LocalDeclarationStatementSyntax statement }
			|| statement.UsingKeyword != default
			|| !IsAsync(statement))
		{
			return;
		}

		context.RegisterCodeFix(
			CodeAction.Create(Title, _ => Task.FromResult(Declare(context.Document, root, statement)), equivalenceKey: Title),
			context.Diagnostics);
	}

	// await is allowed in the innermost function around the statement: an async method, local function or lambda.
	private static bool IsAsync(SyntaxNode node)
	{
		foreach (SyntaxNode ancestor in node.Ancestors())
		{
			switch (ancestor)
			{
				case AnonymousFunctionExpressionSyntax function:
					return function.AsyncKeyword != default;
				case LocalFunctionStatementSyntax local:
					return local.Modifiers.Any(SyntaxKind.AsyncKeyword);
				case MethodDeclarationSyntax method:
					return method.Modifiers.Any(SyntaxKind.AsyncKeyword);
				case BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or GlobalStatementSyntax:
					return ancestor is GlobalStatementSyntax;
			}
		}

		return false;
	}

	private static Document Declare(Document document, SyntaxNode root, LocalDeclarationStatementSyntax statement)
	{
		// The statement's leading trivia (indentation, a comment) moves to await; using follows with one space.
		SyntaxTriviaList leading = statement.GetLeadingTrivia();
		LocalDeclarationStatementSyntax declared = statement
			.WithoutLeadingTrivia()
			.WithAwaitKeyword(SyntaxFactory.Token(leading, SyntaxKind.AwaitKeyword, SyntaxFactory.TriviaList(SyntaxFactory.Space)))
			.WithUsingKeyword(SyntaxFactory.Token(SyntaxTriviaList.Empty, SyntaxKind.UsingKeyword, SyntaxFactory.TriviaList(SyntaxFactory.Space)));

		// A modifier (const is impossible here) keeps its place after using: await using var page = ...
		return document.WithSyntaxRoot(root.ReplaceNode(statement, declared));
	}
}
