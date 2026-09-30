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

namespace System.Rests;

/// <summary>
/// "Make partial" for XRR005: adds the <c>partial</c> modifier to the REST request and to every type containing it that
/// lacks it, last among the modifiers, where C# requires it.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(RestRequestPartialCodeFix))]
[Shared]
public sealed class RestRequestPartialCodeFix : CodeFixProvider
{
	private const string Title = "Make partial";

	/// <inheritdoc/>
	public override ImmutableArray<string> FixableDiagnosticIds { get; } = ["XRR005"];

	/// <inheritdoc/>
	public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

	/// <inheritdoc/>
	public override async Task RegisterCodeFixesAsync(CodeFixContext context)
	{
		SyntaxNode? root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
		if (root?.FindNode(context.Span).AncestorsAndSelf().OfType<TypeDeclarationSyntax>().FirstOrDefault() is not { } declaration)
		{
			return;
		}

		context.RegisterCodeFix(
			CodeAction.Create(Title, _ => Task.FromResult(MakePartial(context.Document, root, declaration)), equivalenceKey: Title),
			context.Diagnostics);
	}

	private static Document MakePartial(Document document, SyntaxNode root, TypeDeclarationSyntax declaration)
	{
		TypeDeclarationSyntax[] targets = [.. declaration.AncestorsAndSelf().OfType<TypeDeclarationSyntax>()
			.Where(type => !type.Modifiers.Any(SyntaxKind.PartialKeyword))];
		return document.WithSyntaxRoot(root.ReplaceNodes(targets, static (_, rewritten) => AddPartial(rewritten)));
	}

	private static TypeDeclarationSyntax AddPartial(TypeDeclarationSyntax declaration)
	{
		SyntaxTriviaList space = SyntaxFactory.TriviaList(SyntaxFactory.Space);
		if (declaration.Modifiers.Count > 0)
		{
			return declaration.AddModifiers(SyntaxFactory.Token(SyntaxTriviaList.Empty, SyntaxKind.PartialKeyword, space));
		}

		// No modifier: 'partial' takes over the keyword's leading trivia (indentation, comments).
		SyntaxToken keyword = declaration.Keyword;
		return declaration
			.WithKeyword(keyword.WithLeadingTrivia(SyntaxTriviaList.Empty))
			.WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(keyword.LeadingTrivia, SyntaxKind.PartialKeyword, space)));
	}
}
