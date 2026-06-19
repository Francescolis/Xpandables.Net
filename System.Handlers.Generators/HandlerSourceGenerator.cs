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
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace System.Handlers;

/// <summary>
/// Incremental source generator that creates handler dispatcher registrations for classes implementing
/// IRequestHandler{TRequest, TResponse}.
/// </summary>
/// <remarks>Generates a static extension method that registers singleton request dispatchers for each unique
/// request type during compilation.</remarks>
[Generator]
public sealed class HandlerSourceGenerator : IIncrementalGenerator
{
	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<HandlerInfo?> handlers = context.SyntaxProvider
			.CreateSyntaxProvider(
				static (node, _) => node is ClassDeclarationSyntax cds && cds.BaseList != null,
				static (ctx, _) => GetHandlerCandidate(ctx))
			.Where(static m => m is not null);

		IncrementalValueProvider<(Compilation Left, ImmutableArray<HandlerInfo?> Right)> compilationAndHandlers =
			context.CompilationProvider.Combine(handlers.Collect());

		context.RegisterSourceOutput(compilationAndHandlers,
			static (spc, source) => Execute(source.Left, source.Right!, spc));
	}

	private static HandlerInfo? GetHandlerCandidate(GeneratorSyntaxContext context)
	{
		var classDecl = (ClassDeclarationSyntax)context.Node;

		foreach (BaseTypeSyntax baseType in classDecl.BaseList!.Types)
		{
			if (context.SemanticModel.GetSymbolInfo(baseType.Type).Symbol is not INamedTypeSymbol symbol)
			{
				continue;
			}

			if (symbol.OriginalDefinition.ToString() == "IRequestHandler<TRequest, TResponse>")
			{
				ITypeSymbol requestType = symbol.TypeArguments[0];
				ITypeSymbol responseType = symbol.TypeArguments[1];

				return new HandlerInfo
				{
					HandlerName = classDecl.Identifier.Text,
					RequestType = requestType.ToDisplayString(),
					ResponseType = responseType.ToDisplayString()
				};
			}
		}

		return null;
	}

	private static void Execute(
		Compilation compilation,
		IReadOnlyList<HandlerInfo?> handlers,
		SourceProductionContext context)
	{
		IEnumerable<HandlerInfo?> validHandlers = handlers.Where(h => h != null).GroupBy(h => h!.RequestType).Select(g => g.First());

		string source = Generate(validHandlers!);

		context.AddSource("Handlers.Dispatchers.g.cs", source);
	}

	private static string Generate(IEnumerable<HandlerInfo> handlers)
	{
		var sb = new StringBuilder();

		sb.AppendLine("""
using Microsoft.Extensions.DependencyInjection;

namespace Systems.Handlers.Generated;

public static class GeneratedHandlerExtensions
{
    public static IServiceCollection AddGeneratedHandlerDispatchers(this IServiceCollection services)
    {
""");

		foreach (HandlerInfo h in handlers)
		{
			sb.AppendLine($"""
        services.AddSingleton<IRequestDispatcher>(
            new RequestDispatcher<{h.RequestType}, {h.ResponseType}>());
""");
		}

		sb.AppendLine("""
        return services;
    }
}
""");

		return sb.ToString();
	}

	private sealed record HandlerInfo
	{
		public string HandlerName { get; set; } = string.Empty;
		public string RequestType { get; set; } = string.Empty;
		public string ResponseType { get; set; } = string.Empty;
	}
}
