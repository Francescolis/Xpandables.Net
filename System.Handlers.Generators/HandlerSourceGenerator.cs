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
		IncrementalValuesProvider<RegistrationInfo?> candidates = context.SyntaxProvider.CreateSyntaxProvider(
			static (node, _) => node is ClassDeclarationSyntax cds && cds.BaseList != null,
			static (ctx, _) => Analyze(ctx))
			.Where(static x => x is not null);

		IncrementalValueProvider<(Compilation Left, ImmutableArray<RegistrationInfo?> Right)> combined = context.CompilationProvider.Combine(candidates.Collect());

		context.RegisterSourceOutput(combined,
			static (spc, source) => Execute(source.Left, source.Right!, spc));
	}

	// ✅ ANALYSE
	private static RegistrationInfo? Analyze(GeneratorSyntaxContext ctx)
	{
		Compilation compilation = ctx.SemanticModel.Compilation;

		INamedTypeSymbol? requestHandler = compilation.GetTypeByMetadataName("System.Handlers.IRequestHandler`2");
		INamedTypeSymbol? behavior = compilation.GetTypeByMetadataName("System.Handlers.IPipelineBehavior`2");
		INamedTypeSymbol? pre = compilation.GetTypeByMetadataName("System.Handlers.IPipelinePreBehavior`2");
		INamedTypeSymbol? post = compilation.GetTypeByMetadataName("System.Handlers.IPipelinePostBehavior`2");
		INamedTypeSymbol? exception = compilation.GetTypeByMetadataName("System.Handlers.IRequestHandlerException`2");

		ISymbol? symbol = ctx.SemanticModel.GetDeclaredSymbol((ClassDeclarationSyntax)ctx.Node);
		if (symbol is not INamedTypeSymbol type)
		{
			return null;
		}

		foreach (INamedTypeSymbol iface in type.AllInterfaces)
		{
			if (!iface.IsGenericType)
			{
				continue;
			}

			INamedTypeSymbol def = iface.OriginalDefinition;

			if (SymbolEqualityComparer.Default.Equals(def, requestHandler))
			{
				return new RegistrationInfo
				{
					Type = type,
					Request = iface.TypeArguments[0],
					Response = iface.TypeArguments[1],
					Kind = Kind.Handler
				};
			}

			if (SymbolEqualityComparer.Default.Equals(def, behavior))
			{
				return new RegistrationInfo
				{
					Type = type,
					Request = iface.TypeArguments[0],
					Response = iface.TypeArguments[1],
					Kind = Kind.Behavior
				};
			}

			if (SymbolEqualityComparer.Default.Equals(def, pre))
			{
				return new RegistrationInfo
				{
					Type = type,
					Request = iface.TypeArguments[0],
					Response = iface.TypeArguments[1],
					Kind = Kind.Pre
				};
			}

			if (SymbolEqualityComparer.Default.Equals(def, post))
			{
				return new RegistrationInfo
				{
					Type = type,
					Request = iface.TypeArguments[0],
					Response = iface.TypeArguments[1],
					Kind = Kind.Post
				};
			}

			if (SymbolEqualityComparer.Default.Equals(def, exception))
			{
				return new RegistrationInfo
				{
					Type = type,
					Request = iface.TypeArguments[0],
					Response = iface.TypeArguments[1],
					Kind = Kind.Exception
				};
			}
		}

		return null;
	}

	// ✅ EXECUTION
	private static void Execute(
		Compilation compilation,
		IReadOnlyList<RegistrationInfo?> items,
		SourceProductionContext context)
	{
		var valid = items.Where(x => x != null).Select(x => x!).ToList();

		if (valid.Count == 0)
		{
			return;
		}

		IEnumerable<IGrouping<(ITypeSymbol Request, ITypeSymbol Response), RegistrationInfo>> grouped = valid.GroupBy(x => (x.Request, x.Response));

		var sb = new StringBuilder();

		sb.Append("""
using Microsoft.Extensions.DependencyInjection;
using System.Handlers;

namespace System.Handlers.Generated;

public static class ServiceCollectionGeneratedHandlerExtensions
{
    public static IServiceCollection AddXHandlersGenerated(this IServiceCollection services)
    {
        var provider = services.BuildServiceProvider();
        var options = provider.GetService<HandlerOptions>() ?? HandlerOptions.Default;
""");

		foreach (IGrouping<(ITypeSymbol Request, ITypeSymbol Response), RegistrationInfo>? group in grouped)
		{
			GenerateGroup(sb, group);
		}

		sb.Append("""
        return services;
    }
}
""");

		context.AddSource("Handlers.GeneratedRegistration.g.cs", sb.ToString());
	}

	// ✅ GENERATION PAR GROUPE
	private static void GenerateGroup(
		StringBuilder sb,
		IGrouping<(ITypeSymbol Request, ITypeSymbol Response), RegistrationInfo> group)
	{
		string request = group.Key.Request.ToDisplayString();
		string response = group.Key.Response.ToDisplayString();

		RegistrationInfo handler = group.FirstOrDefault(x => x.Kind == Kind.Handler);
		if (handler == null)
		{
			return;
		}

		sb.AppendLine($"""
        // ===== {request} -> {response} =====
        services.AddXHandler<{request}, {response}, {handler.Type.ToDisplayString()}>();
""");

		GenerateOrdered(sb,
			[.. group.Where(x => x.Kind == Kind.Pre)],
			request,
			response,
			"AddXPipelinePreBehavior");

		GenerateOrdered(sb,
			[.. group.Where(x => x.Kind == Kind.Behavior)],
			request,
			response,
			"AddXPipelineBehavior");

		GenerateOrdered(sb,
			[.. group.Where(x => x.Kind == Kind.Post)],
			request,
			response,
			"AddXPipelinePostBehavior");

		foreach (RegistrationInfo? ex in group.Where(x => x.Kind == Kind.Exception))
		{
			sb.AppendLine($"""
        services.AddXHandlerException<{request}, {response}, {ex.Type.ToDisplayString()}>();
""");
		}
	}

	// ✅ ORDERED GENERATION (NO SORT RUNTIME)
	private static void GenerateOrdered(
		StringBuilder sb,
		RegistrationInfo[] items,
		string request,
		string response,
		string method)
	{
		if (items.Length == 0)
		{
			return;
		}

		foreach (RegistrationInfo item in items)
		{
			Emit(sb, item, request, response, method);
		}
	}

	private static void Emit(
		StringBuilder sb,
		RegistrationInfo item,
		string request,
		string response,
		string method)
	{
		string name = Normalize(item.Type.Name);

		if (name == "ExceptionBehavior")
		{
			sb.AppendLine("            services.AddXExceptionBehavior();");
		}
		else if (name == "CachingBehavior")
		{
			sb.AppendLine("            services.AddXCachingBehavior();");
		}
		else if (name == "AuthorizationBehavior")
		{
			sb.AppendLine("            services.AddXAuthorizationBehavior();");
		}
		else
		{
			sb.AppendLine($"""
            services.{method}<{request}, {response}, {item.Type.ToDisplayString()}>();
""");
		}
	}

	private static string Normalize(string name)
		=> name.Split('`')[0];

	// ✅ YOUR STRUCTURE
	private sealed record RegistrationInfo
	{
		public INamedTypeSymbol Type { get; set; } = default!;
		public ITypeSymbol Request { get; set; } = default!;
		public ITypeSymbol Response { get; set; } = default!;
		public Kind Kind { get; set; }
	}

	private enum Kind
	{
		Handler,
		Behavior,
		Pre,
		Post,
		Exception
	}
}
