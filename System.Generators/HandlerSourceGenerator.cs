using System.Collections.Immutable;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace System.Handlers;

/// <summary>
/// Incremental source generator that creates handler dispatcher registrations for classes implementing
/// handler-related interfaces.
/// </summary>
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

		// Response interfaces
		INamedTypeSymbol? requestHandler = compilation.GetTypeByMetadataName("System.Handlers.IRequestHandler`2");
		INamedTypeSymbol? requestVoidHandler = compilation.GetTypeByMetadataName("System.Handlers.IRequestHandler`1");
		INamedTypeSymbol? responseGeneric = compilation.GetTypeByMetadataName("System.Handlers.IRequest`1");
		INamedTypeSymbol? behavior = compilation.GetTypeByMetadataName("System.Handlers.IPipelineBehavior`2");
		INamedTypeSymbol? voidBehavior = compilation.GetTypeByMetadataName("System.Handlers.IPipelineBehavior`1");
		INamedTypeSymbol? pre = compilation.GetTypeByMetadataName("System.Handlers.IPipelinePreBehavior`1");
		INamedTypeSymbol? post = compilation.GetTypeByMetadataName("System.Handlers.IPipelinePostBehavior`2");
		INamedTypeSymbol? voidPost = compilation.GetTypeByMetadataName("System.Handlers.IPipelinePostBehavior`1");
		INamedTypeSymbol? exception = compilation.GetTypeByMetadataName("System.Handlers.IRequestHandlerException`2");
		INamedTypeSymbol? voidException = compilation.GetTypeByMetadataName("System.Handlers.IRequestHandlerException`1");

		// Stream interfaces
		INamedTypeSymbol? streamHandler = compilation.GetTypeByMetadataName("System.Handlers.IStreamRequestHandler`2");
		INamedTypeSymbol? streamBehavior = compilation.GetTypeByMetadataName("System.Handlers.IStreamPipelineBehavior`2");
		INamedTypeSymbol? streamPost = compilation.GetTypeByMetadataName("System.Handlers.IStreamPipelinePostBehavior`2");

		// Paged stream interfaces
		INamedTypeSymbol? pagedHandler = compilation.GetTypeByMetadataName("System.Handlers.IStreamPagedRequestHandler`2");
		INamedTypeSymbol? pagedBehavior = compilation.GetTypeByMetadataName("System.Handlers.IStreamPagedPipelineBehavior`2");
		INamedTypeSymbol? pagedPost = compilation.GetTypeByMetadataName("System.Handlers.IStreamPagedPipelinePostBehavior`2");

		// Built-in behavior definitions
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

			// Response handler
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
			// Void handler
			else if (requestVoidHandler is not null && SymbolEqualityComparer.Default.Equals(def, requestVoidHandler))
			{
				builder.Add(new RegistrationInfo
				{
					TypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					RequestName = iface.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					ResponseName = "",
					Kind = Kind.VoidHandler
				});
			}
			// Response pipeline behavior
			else if (behavior is not null && SymbolEqualityComparer.Default.Equals(def, behavior))
			{
				BuiltInKind builtIn = GetBuiltInKind(type.OriginalDefinition, exceptionBehaviorDef, cachingBehaviorDef, authorizationBehaviorDef);

				builder.Add(new RegistrationInfo
				{
					TypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					RequestName = iface.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					ResponseName = iface.TypeArguments[1].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					Kind = Kind.Behavior,
					BuiltInKind = builtIn
				});
			}
			// Void pipeline behavior
			else if (voidBehavior is not null && SymbolEqualityComparer.Default.Equals(def, voidBehavior))
			{
				BuiltInKind builtIn = GetBuiltInKind(type.OriginalDefinition, exceptionBehaviorDef, cachingBehaviorDef, authorizationBehaviorDef);

				builder.Add(new RegistrationInfo
				{
					TypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					RequestName = iface.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					ResponseName = "",
					Kind = Kind.VoidBehavior,
					BuiltInKind = builtIn
				});
			}
			// Pre-behavior (shared: void, response, stream, paged)
			else if (pre is not null && SymbolEqualityComparer.Default.Equals(def, pre))
			{
				string responseName = "";
				if (responseGeneric is not null && iface.TypeArguments[0] is INamedTypeSymbol requestType)
				{
					foreach (INamedTypeSymbol ri in requestType.AllInterfaces)
					{
						if (ri.IsGenericType && SymbolEqualityComparer.Default.Equals(ri.OriginalDefinition, responseGeneric))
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
			// Response pipeline post-behavior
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
			// Void pipeline post-behavior
			else if (voidPost is not null && SymbolEqualityComparer.Default.Equals(def, voidPost))
			{
				builder.Add(new RegistrationInfo
				{
					TypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					RequestName = iface.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					ResponseName = "",
					Kind = Kind.VoidPost
				});
			}
			// Response exception handler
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
			// Void exception handler
			else if (voidException is not null && SymbolEqualityComparer.Default.Equals(def, voidException))
			{
				builder.Add(new RegistrationInfo
				{
					TypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					RequestName = iface.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					ResponseName = "",
					Kind = Kind.VoidException
				});
			}
			// Stream handler
			else if (streamHandler is not null && SymbolEqualityComparer.Default.Equals(def, streamHandler))
			{
				builder.Add(new RegistrationInfo
				{
					TypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					RequestName = iface.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					ResponseName = iface.TypeArguments[1].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					Kind = Kind.StreamHandler
				});
			}
			// Stream pipeline behavior
			else if (streamBehavior is not null && SymbolEqualityComparer.Default.Equals(def, streamBehavior))
			{
				builder.Add(new RegistrationInfo
				{
					TypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					RequestName = iface.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					ResponseName = iface.TypeArguments[1].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					Kind = Kind.StreamBehavior
				});
			}
			// Stream pipeline post-behavior
			else if (streamPost is not null && SymbolEqualityComparer.Default.Equals(def, streamPost))
			{
				builder.Add(new RegistrationInfo
				{
					TypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					RequestName = iface.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					ResponseName = iface.TypeArguments[1].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					Kind = Kind.StreamPost
				});
			}
			// Paged stream handler
			else if (pagedHandler is not null && SymbolEqualityComparer.Default.Equals(def, pagedHandler))
			{
				builder.Add(new RegistrationInfo
				{
					TypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					RequestName = iface.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					ResponseName = iface.TypeArguments[1].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					Kind = Kind.StreamPagedHandler
				});
			}
			// Paged stream pipeline behavior
			else if (pagedBehavior is not null && SymbolEqualityComparer.Default.Equals(def, pagedBehavior))
			{
				builder.Add(new RegistrationInfo
				{
					TypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					RequestName = iface.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					ResponseName = iface.TypeArguments[1].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					Kind = Kind.StreamPagedBehavior
				});
			}
			// Paged stream pipeline post-behavior
			else if (pagedPost is not null && SymbolEqualityComparer.Default.Equals(def, pagedPost))
			{
				builder.Add(new RegistrationInfo
				{
					TypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					RequestName = iface.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					ResponseName = iface.TypeArguments[1].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					Kind = Kind.StreamPagedPost
				});
			}
		}

		return builder.ToImmutable();
	}

	private static BuiltInKind GetBuiltInKind(
		INamedTypeSymbol typeDef,
		INamedTypeSymbol? exceptionBehaviorDef,
		INamedTypeSymbol? cachingBehaviorDef,
		INamedTypeSymbol? authorizationBehaviorDef)
	{
		if (exceptionBehaviorDef is not null && SymbolEqualityComparer.Default.Equals(typeDef, exceptionBehaviorDef))
		{
			return BuiltInKind.ExceptionBehavior;
		}

		if (cachingBehaviorDef is not null && SymbolEqualityComparer.Default.Equals(typeDef, cachingBehaviorDef))
		{
			return BuiltInKind.CachingBehavior;
		}

		if (authorizationBehaviorDef is not null && SymbolEqualityComparer.Default.Equals(typeDef, authorizationBehaviorDef))
		{
			return BuiltInKind.AuthorizationBehavior;
		}

		return BuiltInKind.None;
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

		IEnumerable<IGrouping<(string RequestName, string ResponseName), RegistrationInfo>> grouped = valid.GroupBy(x => (x.RequestName, x.ResponseName));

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
		}
		else
		{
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

		GenerateMediator(valid, context);
	}

	private static void GenerateGroup(
		StringBuilder sb,
		IGrouping<(string RequestName, string ResponseName), RegistrationInfo> group)
	{
		string request = group.Key.RequestName;
		string response = group.Key.ResponseName;

		bool hasAny = false;
		StringBuilder section = new();

		// Response handler (with response type)
		RegistrationInfo? responseHandler = group.FirstOrDefault(x => x.Kind == Kind.Handler);
		if (responseHandler is not null)
		{
			hasAny = true;
			section.AppendLine($"""
        // ===== {request} -> {response} =====
        services.AddXRequestHandler<{request}, {response}, {responseHandler.TypeName}>();
""");
			GenerateOrdered(section, [.. group.Where(x => x.Kind == Kind.Pre)], request, response, "AddXPipelinePreBehavior", Kind.Pre);
			GenerateOrdered(section, [.. group.Where(x => x.Kind == Kind.Behavior)], request, response, "AddXPipelineBehavior", Kind.Behavior);
			GenerateOrdered(section, [.. group.Where(x => x.Kind == Kind.Post)], request, response, "AddXPipelinePostBehavior", Kind.Post);

			foreach (RegistrationInfo ex in group.Where(x => x.Kind == Kind.Exception))
			{
				section.AppendLine($"""
        services.AddXRequestHandlerException<{request}, {response}, {ex.TypeName}>();
""");
			}
		}

		// Void handler
		RegistrationInfo? voidHandler = group.FirstOrDefault(x => x.Kind == Kind.VoidHandler);
		if (voidHandler is not null)
		{
			hasAny = true;
			section.AppendLine($"""
        // ===== {request} (void) =====
        services.AddXRequestHandler<{request}, {voidHandler.TypeName}>();
""");
			GenerateOrdered(section, [.. group.Where(x => x.Kind == Kind.Pre)], request, response, "AddXPipelinePreBehavior", Kind.Pre);
			GenerateOrdered(section, [.. group.Where(x => x.Kind == Kind.VoidBehavior)], request, response, "AddXPipelineBehavior", Kind.VoidBehavior);
			GenerateOrdered(section, [.. group.Where(x => x.Kind == Kind.VoidPost)], request, response, "AddXPipelinePostBehavior", Kind.VoidPost);

			foreach (RegistrationInfo ex in group.Where(x => x.Kind == Kind.VoidException))
			{
				section.AppendLine($"""
        services.AddXRequestHandlerException<{request}, {ex.TypeName}>();
""");
			}
		}

		// Stream handler
		RegistrationInfo? streamHandler = group.FirstOrDefault(x => x.Kind == Kind.StreamHandler);
		if (streamHandler is not null)
		{
			hasAny = true;
			section.AppendLine($"""
        // ===== {request} -> {response} (stream) =====
        services.AddXStreamRequestHandler<{request}, {response}, {streamHandler.TypeName}>();
""");
			GenerateOrdered(section, [.. group.Where(x => x.Kind == Kind.StreamBehavior)], request, response, "AddXStreamPipelineBehavior", Kind.StreamBehavior);
			GenerateOrdered(section, [.. group.Where(x => x.Kind == Kind.StreamPost)], request, response, "AddXStreamPipelinePostBehavior", Kind.StreamPost);
		}

		// Paged stream handler
		RegistrationInfo? pagedHandler = group.FirstOrDefault(x => x.Kind == Kind.StreamPagedHandler);
		if (pagedHandler is not null)
		{
			hasAny = true;
			section.AppendLine($"""
        // ===== {request} -> {response} (paged) =====
        services.AddXStreamPagedRequestHandler<{request}, {response}, {pagedHandler.TypeName}>();
""");
			GenerateOrdered(section, [.. group.Where(x => x.Kind == Kind.StreamPagedBehavior)], request, response, "AddXStreamPagedPipelineBehavior", Kind.StreamPagedBehavior);
			GenerateOrdered(section, [.. group.Where(x => x.Kind == Kind.StreamPagedPost)], request, response, "AddXStreamPagedPipelinePostBehavior", Kind.StreamPagedPost);
		}

		if (hasAny)
		{
			sb.Append(section);
		}
	}

	private static void GenerateOrdered(
		StringBuilder sb,
		RegistrationInfo[] items,
		string request,
		string response,
		string method,
		Kind kind)
	{
		if (items.Length == 0)
		{
			return;
		}

		foreach (RegistrationInfo item in items)
		{
			Emit(sb, item, request, response, method, kind);
		}
	}

	private static void Emit(
		StringBuilder sb,
		RegistrationInfo item,
		string request,
		string response,
		string method,
		Kind kind)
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
				// Pre-behaviors use 2 type args; void registrations have empty response; others use 3
				string args;
				if (kind == Kind.Pre)
				{
					args = $"<{request}, {item.TypeName}>";
				}
				else if (string.IsNullOrEmpty(response))
				{
					// Void registrations — only 2 type args for handler, 2 for behavior
					// Void handler, void exception handler and void behaviour all register with two type
					// args, so the response check alone decides this; there is nothing left to branch on.
					args = $"<{request}, {item.TypeName}>";
				}
				else
				{
					args = $"<{request}, {response}, {item.TypeName}>";
				}

				sb.AppendLine($"""
            services.{method}{args}();
""");
				break;
		}
	}

	private static void GenerateMediator(
		List<RegistrationInfo> valid,
		SourceProductionContext context)
	{
		var responsePairs = valid
			.Where(x => x.Kind == Kind.Handler)
			.Select(x => (x.RequestName, x.ResponseName))
			.Distinct()
			.ToList();

		var streamPairs = valid
			.Where(x => x.Kind == Kind.StreamHandler)
			.Select(x => (x.RequestName, x.ResponseName))
			.Distinct()
			.ToList();

		var pagedPairs = valid
			.Where(x => x.Kind == Kind.StreamPagedHandler)
			.Select(x => (x.RequestName, x.ResponseName))
			.Distinct()
			.ToList();

		if (responsePairs.Count == 0 && streamPairs.Count == 0 && pagedPairs.Count == 0)
		{
			return;
		}

		var sb = new StringBuilder();

		sb.Append("""
using System;
using System.Collections.Generic;
using System.Handlers;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Generated;

public sealed class GeneratedMediator : IMediator
{
    private readonly IServiceProvider _provider;

    public GeneratedMediator(IServiceProvider provider)
    {
        _provider = provider;
    }

    public ValueTask SendAsync<TRequest>(TRequest request, CancellationToken cancellationToken = default)
        where TRequest : class, IRequest
    {
        return RequestPipelineCache<TRequest>.HandlerAsync(_provider, request, cancellationToken);
    }

    public ValueTask<TResponse> SendAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
        where TRequest : class, IRequest<TResponse>
    {
        return RequestPipelineCache<TRequest, TResponse>.HandlerAsync(_provider, request, cancellationToken);
    }

""");

		// Response convenience
		EmitSendAsyncConvenience(sb, responsePairs);

		sb.Append("""
    public IAsyncEnumerable<TResponse> CreateStreamAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
        where TRequest : class, IStreamRequest<TResponse>
    {
        return StreamPipelineCache<TRequest, TResponse>.HandlerAsync(_provider, request, cancellationToken);
    }

""");

		// Stream convenience
		EmitCreateStreamConvenience(sb, streamPairs);

		sb.Append("""
    public IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
        where TRequest : class, IStreamPagedRequest<TResponse>
    {
        return StreamPagedPipelineCache<TRequest, TResponse>.HandlerAsync(_provider, request, cancellationToken);
    }

""");

		// Paged convenience
		EmitCreateStreamPagedConvenience(sb, pagedPairs);

		sb.Append("""
}

public static class GeneratedMediatorRegistration
{
    public static IServiceCollection AddMediator(this IServiceCollection services)
    {
        services.AddScoped<IMediator, GeneratedMediator>();
        return services;
    }
}
""");

		context.AddSource("Handlers.GeneratedMediator.g.cs", sb.ToString());
	}

	private static void EmitSendAsyncConvenience(
		StringBuilder sb,
		List<(string RequestName, string ResponseName)> pairs)
	{
		sb.Append("""
    public ValueTask<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

""");

		for (int i = 0; i < pairs.Count; i++)
		{
			sb.Append($"""
        if (request is {pairs[i].RequestName} r{i})
            return (ValueTask<TResponse>)(object)RequestPipelineCache<{pairs[i].RequestName}, {pairs[i].ResponseName}>.HandlerAsync(_provider, r{i}, cancellationToken);

""");
		}

		sb.Append("""
        throw new InvalidOperationException($"No handler registered for request type '{request.GetType()}'.");
    }

""");
	}

	private static void EmitCreateStreamConvenience(
		StringBuilder sb,
		List<(string RequestName, string ResponseName)> pairs)
	{
		sb.Append("""
    public IAsyncEnumerable<TResponse> CreateStreamAsync<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

""");

		for (int i = 0; i < pairs.Count; i++)
		{
			sb.Append($"""
        if (request is {pairs[i].RequestName} s{i})
            return (IAsyncEnumerable<TResponse>)(object)StreamPipelineCache<{pairs[i].RequestName}, {pairs[i].ResponseName}>.HandlerAsync(_provider, s{i}, cancellationToken);

""");
		}

		sb.Append("""
        throw new InvalidOperationException($"No handler registered for request type '{request.GetType()}'.");
    }

""");
	}

	private static void EmitCreateStreamPagedConvenience(
		StringBuilder sb,
		List<(string RequestName, string ResponseName)> pairs)
	{
		sb.Append("""
    public IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TResponse>(IStreamPagedRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

""");

		for (int i = 0; i < pairs.Count; i++)
		{
			sb.Append($"""
        if (request is {pairs[i].RequestName} p{i})
            return (IAsyncPagedEnumerable<TResponse>)(object)StreamPagedPipelineCache<{pairs[i].RequestName}, {pairs[i].ResponseName}>.HandlerAsync(_provider, p{i}, cancellationToken);

""");
		}

		sb.Append("""
        throw new InvalidOperationException($"No handler registered for request type '{request.GetType()}'.");
    }

""");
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
		VoidHandler,
		Behavior,
		VoidBehavior,
		Pre,
		Post,
		VoidPost,
		Exception,
		VoidException,
		StreamHandler,
		StreamBehavior,
		StreamPost,
		StreamPagedHandler,
		StreamPagedBehavior,
		StreamPagedPost
	}

	private enum BuiltInKind
	{
		None,
		ExceptionBehavior,
		CachingBehavior,
		AuthorizationBehavior
	}
}
