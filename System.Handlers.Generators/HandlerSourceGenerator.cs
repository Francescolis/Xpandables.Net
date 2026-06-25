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
		IncrementalValuesProvider<ImmutableArray<RegistrationInfo>> candidates = context.SyntaxProvider.CreateSyntaxProvider(
			static (node, _) => node is ClassDeclarationSyntax cds && cds.BaseList != null,
			static (ctx, _) => Analyze(ctx))
			.Where(static x => !x.IsEmpty);

		IncrementalValueProvider<(Compilation Left, ImmutableArray<ImmutableArray<RegistrationInfo>> Right)> combined = context.CompilationProvider.Combine(candidates.Collect());

		context.RegisterSourceOutput(combined,
			static (spc, source) => Execute(source.Left, source.Right, spc));
	}

	private static ImmutableArray<RegistrationInfo> Analyze(GeneratorSyntaxContext ctx)
	{
		Compilation compilation = ctx.SemanticModel.Compilation;

		INamedTypeSymbol? requestHandler = compilation.GetTypeByMetadataName("System.Handlers.IRequestHandler`2");
		INamedTypeSymbol? requestGeneric = compilation.GetTypeByMetadataName("System.Handlers.IRequest`1");
		INamedTypeSymbol? behavior = compilation.GetTypeByMetadataName("System.Handlers.IPipelineBehavior`2");
		INamedTypeSymbol? pre = compilation.GetTypeByMetadataName("System.Handlers.IPipelinePreBehavior`1");
		INamedTypeSymbol? post = compilation.GetTypeByMetadataName("System.Handlers.IPipelinePostBehavior`2");
		INamedTypeSymbol? exception = compilation.GetTypeByMetadataName("System.Handlers.IRequestHandlerException`2");

		INamedTypeSymbol? exceptionBehaviorDef = compilation.GetTypeByMetadataName("System.Handlers.ExceptionBehavior`2");
		INamedTypeSymbol? cachingBehaviorDef = compilation.GetTypeByMetadataName("System.Handlers.CachingBehavior`2");
		INamedTypeSymbol? authorizationBehaviorDef = compilation.GetTypeByMetadataName("System.Handlers.AuthorizationBehavior`2");

		ISymbol? symbol = ctx.SemanticModel.GetDeclaredSymbol((ClassDeclarationSyntax)ctx.Node);
		if (symbol is not INamedTypeSymbol type)
		{
			return [];
		}

		ImmutableArray<RegistrationInfo>.Builder builder = ImmutableArray.CreateBuilder<RegistrationInfo>();

		foreach (INamedTypeSymbol iface in type.AllInterfaces)
		{
			if (!iface.IsGenericType)
			{
				continue;
			}

			INamedTypeSymbol def = iface.OriginalDefinition;

			if (requestHandler is not null && SymbolEqualityComparer.Default.Equals(def, requestHandler))
			{
				builder.Add(new RegistrationInfo
				{
					TypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					RequestName = iface.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					ResponseName = iface.TypeArguments[1].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					Kind = Kind.Handler
				});
			}
			else if (behavior is not null && SymbolEqualityComparer.Default.Equals(def, behavior))
			{
				BuiltInKind builtIn = BuiltInKind.None;
				if (exceptionBehaviorDef is not null && SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, exceptionBehaviorDef))
				{
					builtIn = BuiltInKind.ExceptionBehavior;
				}
				else if (cachingBehaviorDef is not null && SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, cachingBehaviorDef))
				{
					builtIn = BuiltInKind.CachingBehavior;
				}
				else if (authorizationBehaviorDef is not null && SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, authorizationBehaviorDef))
				{
					builtIn = BuiltInKind.AuthorizationBehavior;
				}

				builder.Add(new RegistrationInfo
				{
					TypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					RequestName = iface.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					ResponseName = iface.TypeArguments[1].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					Kind = Kind.Behavior,
					BuiltInKind = builtIn
				});
			}
			else if (pre is not null && SymbolEqualityComparer.Default.Equals(def, pre))
			{
				string responseName = "";
				if (requestGeneric is not null && iface.TypeArguments[0] is INamedTypeSymbol requestType)
				{
					foreach (INamedTypeSymbol ri in requestType.AllInterfaces)
					{
						if (ri.IsGenericType && SymbolEqualityComparer.Default.Equals(ri.OriginalDefinition, requestGeneric))
						{
							responseName = ri.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
							break;
						}
					}
				}

				builder.Add(new RegistrationInfo
				{
					TypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					RequestName = iface.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					ResponseName = responseName,
					Kind = Kind.Pre
				});
			}
			else if (post is not null && SymbolEqualityComparer.Default.Equals(def, post))
			{
				builder.Add(new RegistrationInfo
				{
					TypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					RequestName = iface.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					ResponseName = iface.TypeArguments[1].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					Kind = Kind.Post
				});
			}
			else if (exception is not null && SymbolEqualityComparer.Default.Equals(def, exception))
			{
				builder.Add(new RegistrationInfo
				{
					TypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					RequestName = iface.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					ResponseName = iface.TypeArguments[1].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					Kind = Kind.Exception
				});
			}
		}

		return builder.ToImmutable();
	}

	private static void Execute(
		Compilation compilation,
		ImmutableArray<ImmutableArray<RegistrationInfo>> items,
		SourceProductionContext context)
	{
		List<RegistrationInfo> valid = [];

		foreach (ImmutableArray<RegistrationInfo> arr in items)
		{
			valid.AddRange(arr);
		}

		if (valid.Count == 0)
		{
			context.ReportDiagnostic(
				Diagnostic.Create(
					new DiagnosticDescriptor(
						"HNR001",
						"No handler types found",
						"The HandlerSourceGenerator did not find any types implementing handler-related interfaces.",
						"Usage",
						DiagnosticSeverity.Hidden,
						isEnabledByDefault: true),
					location: null));
			return;
		}

		IEnumerable<IGrouping<(string RequestName, string ResponseName), RegistrationInfo>> grouped = valid.GroupBy(x => (x.RequestName, x.ResponseName));

		var sb = new StringBuilder();

		sb.Append("""
using Microsoft.Extensions.DependencyInjection;
using System.Handlers;

namespace System.Handlers.Generated;

public static class ServiceCollectionGeneratedHandlerExtensions
{
    public static IServiceCollection AddXHandlersGenerated(this IServiceCollection services)
    {
""");

		foreach (IGrouping<(string RequestName, string ResponseName), RegistrationInfo> group in grouped)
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

	private static void GenerateGroup(
		StringBuilder sb,
		IGrouping<(string RequestName, string ResponseName), RegistrationInfo> group)
	{
		string request = group.Key.RequestName;
		string response = group.Key.ResponseName;

		RegistrationInfo handler = group.FirstOrDefault(x => x.Kind == Kind.Handler);
		if (handler is null)
		{
			return;
		}

		sb.AppendLine($"""
        // ===== {request} -> {response} =====
        services.AddXHandler<{request}, {response}, {handler.TypeName}>();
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

		foreach (RegistrationInfo ex in group.Where(x => x.Kind == Kind.Exception))
		{
			sb.AppendLine($"""
        services.AddXHandlerException<{request}, {response}, {ex.TypeName}>();
""");
		}
	}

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
		switch (item.BuiltInKind)
		{
			case BuiltInKind.ExceptionBehavior:
				sb.AppendLine("            services.AddXExceptionBehavior();");
				break;
			case BuiltInKind.CachingBehavior:
				sb.AppendLine("            services.AddXCachingBehavior();");
				break;
			case BuiltInKind.AuthorizationBehavior:
				sb.AppendLine("            services.AddXAuthorizationBehavior();");
				break;
			default:
				string args = item.Kind == Kind.Pre
					? $"<{request}, {item.TypeName}>"
					: $"<{request}, {response}, {item.TypeName}>";
				sb.AppendLine($"""
            services.{method}{args}();
""");
				break;
		}
	}

	private sealed record RegistrationInfo
	{
		public string TypeName { get; set; } = default!;
		public string RequestName { get; set; } = default!;
		public string ResponseName { get; set; } = default!;
		public Kind Kind { get; set; }
		public BuiltInKind BuiltInKind { get; set; } = BuiltInKind.None;
	}

	private enum Kind
	{
		Handler,
		Behavior,
		Pre,
		Post,
		Exception
	}

	private enum BuiltInKind
	{
		None,
		ExceptionBehavior,
		CachingBehavior,
		AuthorizationBehavior
	}
}
