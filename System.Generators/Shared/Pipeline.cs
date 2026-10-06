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
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace System.Generators;

/// <summary>The steps the incremental generators share.</summary>
internal static class Pipeline
{
	/// <summary>The models of <paramref name="source"/>, without the nulls of the nodes that yield none.</summary>
	public static IncrementalValuesProvider<T> WhereNotNull<T>(this IncrementalValuesProvider<T?> source)
		where T : class =>
		source.Where(static model => model is not null).Select(static (model, _) => model!);

	/// <summary>The name of the compilation's assembly, <c>Assembly</c> when it has none.</summary>
	public static IncrementalValueProvider<string> AssemblyName(this IncrementalGeneratorInitializationContext context) =>
		context.CompilationProvider.Select(static (compilation, _) => AssemblyName(compilation));

	/// <summary>The name of <paramref name="compilation"/>'s assembly, <c>Assembly</c> when it has none.</summary>
	public static string AssemblyName(Compilation compilation) => compilation.AssemblyName ?? "Assembly";

	/// <summary>A class or record class declaring a base list: a declaration that can implement a contract.</summary>
	public static bool IsClassWithBaseList(SyntaxNode node) =>
		node switch
		{
			ClassDeclarationSyntax { BaseList: not null } => true,
			RecordDeclarationSyntax { BaseList: not null } record => !record.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword),
			_ => false,
		};

	/// <summary>
	/// Whether <paramref name="node"/> is the first declaration of <paramref name="type"/> that <paramref name="isCandidate"/>
	/// passes: a partial type is parsed once.
	/// </summary>
	public static bool IsFirstCandidate(INamedTypeSymbol type, SyntaxNode node, Func<SyntaxNode, bool> isCandidate, CancellationToken cancellationToken) =>
		type.DeclaringSyntaxReferences.Length <= 1
		|| type.DeclaringSyntaxReferences.Select(declaration => declaration.GetSyntax(cancellationToken)).First(isCandidate) == node;
}
