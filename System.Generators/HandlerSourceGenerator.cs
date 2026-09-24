using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using System.Generators;

namespace System.Handlers;

/// <summary>
/// Incremental source generator that registers the request handlers and pipeline behaviors declared in the
/// assembly (<c>AddXHandlersGenerated()</c>), and emits a mediator that dispatches the known request types without
/// a lookup (<c>AddMediator()</c>).
/// </summary>
/// <remarks>
/// <para>The generated types are <see langword="internal"/> and their names carry the assembly name: two
/// assemblies of one application that both run the generator no longer emit the same public types.</para>
/// <para>The generated mediator dispatches through <c>MediatorDispatch</c>, the same scoped paths the built-in
/// mediator uses, and falls back to the registered handlers for request types it does not know.</para>
/// <para>The pipeline holds only value-equatable models: an edit that does not change a handler leaves the output
/// cached.</para>
/// </remarks>
[Generator]
public sealed class HandlerSourceGenerator : IIncrementalGenerator
{
	private const string HandlersNamespace = "System.Handlers";

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValueProvider<string> assemblyId = context.CompilationProvider
			.Select(static (compilation, _) => NameHelpers.ToIdentifier(compilation.AssemblyName ?? "Assembly"))
			.WithTrackingName(TrackingNames.AssemblyId);

		IncrementalValuesProvider<EquatableArray<RegistrationInfo>> registrations = context.SyntaxProvider
			.CreateSyntaxProvider(
				static (node, _) => node is ClassDeclarationSyntax { BaseList: not null }
					or RecordDeclarationSyntax { BaseList: not null, ClassOrStructKeyword.RawKind: not (int)SyntaxKind.StructKeyword },
				static (ctx, cancellationToken) => Analyze(ctx, cancellationToken))
			.Where(static registrations => registrations.Count > 0)
			.WithTrackingName(TrackingNames.Registrations);

		IncrementalValueProvider<HandlersModel> model = registrations
			.Collect()
			.Combine(assemblyId)
			.Select(static (pair, _) => new HandlersModel(
				pair.Right,
				pair.Left.SelectMany(static r => r).Distinct().ToEquatableArray()))
			.WithTrackingName(TrackingNames.Model);

		context.RegisterSourceOutput(model, static (spc, model) => Execute(spc, model));
	}

	/// <summary>The tracking names of the pipeline steps, for the caching tests.</summary>
	public static class TrackingNames
	{
		/// <summary>The identifier made of the assembly name.</summary>
		public const string AssemblyId = "Handlers.AssemblyId";

		/// <summary>The registrations of one type declaration.</summary>
		public const string Registrations = "Handlers.Registrations";

		/// <summary>The model the sources are emitted from.</summary>
		public const string Model = "Handlers.Model";
	}

	private static EquatableArray<RegistrationInfo> Analyze(GeneratorSyntaxContext ctx, CancellationToken cancellationToken)
	{
		if (ctx.SemanticModel.GetDeclaredSymbol((TypeDeclarationSyntax)ctx.Node, cancellationToken) is not INamedTypeSymbol type)
		{
			return EquatableArray<RegistrationInfo>.Empty;
		}

		BuiltInKind builtIn = GetBuiltInKind(type);

		// The registration methods take a closed, constructible type that the generated code can name: an
		// abstract or open generic type is skipped (assembly scanning closes open generics at run time), and so is
		// a type nested where the assembly cannot reach it. The built-in behaviors are open generics registered by
		// their own methods.
		if (builtIn == BuiltInKind.None && (type.IsAbstract || type.IsStatic || type.TypeParameters.Length > 0 || !IsReachable(type)))
		{
			return EquatableArray<RegistrationInfo>.Empty;
		}

		string typeName = NameHelpers.FullyQualified(type);
		var builder = new List<RegistrationInfo>();

		foreach (INamedTypeSymbol iface in type.AllInterfaces)
		{
			if (!iface.IsGenericType || iface.ContainingNamespace?.ToDisplayString() != HandlersNamespace)
			{
				continue;
			}

			Kind? kind = iface.OriginalDefinition.MetadataName switch
			{
				"IRequestHandler`2" => Kind.Handler,
				"IRequestHandler`1" => Kind.VoidHandler,
				"IPipelineBehavior`2" => Kind.Behavior,
				"IPipelineBehavior`1" => Kind.VoidBehavior,
				"IPipelinePreBehavior`1" => Kind.Pre,
				"IPipelinePostBehavior`2" => Kind.Post,
				"IPipelinePostBehavior`1" => Kind.VoidPost,
				"IRequestHandlerException`2" => Kind.Exception,
				"IRequestHandlerException`1" => Kind.VoidException,
				"IStreamRequestHandler`2" => Kind.StreamHandler,
				"IStreamPipelineBehavior`2" => Kind.StreamBehavior,
				"IStreamPipelinePostBehavior`2" => Kind.StreamPost,
				"IStreamPagedRequestHandler`2" => Kind.StreamPagedHandler,
				"IStreamPagedPipelineBehavior`2" => Kind.StreamPagedBehavior,
				"IStreamPagedPipelinePostBehavior`2" => Kind.StreamPagedPost,
				_ => null
			};

			if (kind is null || (builtIn != BuiltInKind.None && kind is not (Kind.Behavior or Kind.VoidBehavior)))
			{
				continue;
			}

			builder.Add(new RegistrationInfo(
				typeName,
				NameHelpers.FullyQualified(iface.TypeArguments[0]),
				iface.TypeArguments.Length > 1 ? NameHelpers.FullyQualified(iface.TypeArguments[1]) : string.Empty,
				kind.Value,
				builtIn));
		}

		return builder.ToEquatableArray();
	}

	private static BuiltInKind GetBuiltInKind(INamedTypeSymbol type)
	{
		if (type.ContainingNamespace?.ToDisplayString() != HandlersNamespace || type.ContainingType is not null)
		{
			return BuiltInKind.None;
		}

		return type.MetadataName switch
		{
			"ExceptionBehavior`2" => BuiltInKind.ExceptionBehavior,
			"CachingBehavior`2" => BuiltInKind.CachingBehavior,
			"AuthorizationBehavior`2" => BuiltInKind.AuthorizationBehavior,
			_ => BuiltInKind.None
		};
	}

	private static bool IsReachable(INamedTypeSymbol type)
	{
		for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
		{
			if (current.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal))
			{
				return false;
			}
		}

		return true;
	}

	private static void Execute(SourceProductionContext context, HandlersModel model)
	{
		if (model.Registrations.Count == 0)
		{
			context.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.HandlersNotFound, location: null));
			return;
		}

		context.AddSource("Handlers.GeneratedRegistration.g.cs", EmitRegistrations(model));

		string? mediator = EmitMediator(model);
		if (mediator is not null)
		{
			context.AddSource("Handlers.GeneratedMediator.g.cs", mediator);
		}
	}

	private static string EmitRegistrations(HandlersModel model)
	{
		var writer = new SourceWriter();
		writer.Line("using Microsoft.Extensions.DependencyInjection;");
		writer.Line();
		writer.Open("namespace System.Handlers.Generated");
		writer.Line("/// <summary>Registers the request handlers and pipeline behaviors declared in this assembly.</summary>");
		writer.Open($"internal static class ServiceCollectionGeneratedHandlerExtensions_{model.AssemblyId}");
		writer.Line("/// <summary>Registers the request handlers and pipeline behaviors declared in this assembly.</summary>");
		writer.Line("/// <param name=\"services\">The service collection.</param>");
		writer.Line("/// <returns>The service collection for chaining.</returns>");
		writer.Open("public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddXHandlersGenerated(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)");
		writer.Line("global::System.ArgumentNullException.ThrowIfNull(services);");
		writer.Line();

		foreach (BuiltInKind builtIn in model.Registrations.Select(static r => r.BuiltInKind).Where(static b => b != BuiltInKind.None).Distinct())
		{
			writer.Line($"services.AddX{builtIn}();");
		}

		foreach (RegistrationInfo registration in model.Registrations.Where(static r => r.BuiltInKind == BuiltInKind.None))
		{
			writer.Line(registration.Kind switch
			{
				Kind.Handler => Call("AddXRequestHandler", registration, withResponse: true),
				Kind.VoidHandler => Call("AddXRequestHandler", registration, withResponse: false),
				Kind.Behavior => Call("AddXPipelineBehavior", registration, withResponse: true),
				Kind.VoidBehavior => Call("AddXPipelineBehavior", registration, withResponse: false),
				Kind.Pre => Call("AddXPipelinePreBehavior", registration, withResponse: false),
				Kind.Post => Call("AddXPipelinePostBehavior", registration, withResponse: true),
				Kind.VoidPost => Call("AddXPipelinePostBehavior", registration, withResponse: false),
				Kind.Exception => Call("AddXRequestHandlerException", registration, withResponse: true),
				Kind.VoidException => Call("AddXRequestHandlerException", registration, withResponse: false),
				Kind.StreamHandler => Call("AddXStreamRequestHandler", registration, withResponse: true),
				Kind.StreamBehavior => Call("AddXStreamPipelineBehavior", registration, withResponse: true),
				Kind.StreamPost => Call("AddXStreamPipelinePostBehavior", registration, withResponse: true),
				Kind.StreamPagedHandler => Call("AddXStreamPagedRequestHandler", registration, withResponse: true),
				Kind.StreamPagedBehavior => Call("AddXStreamPagedPipelineBehavior", registration, withResponse: true),
				Kind.StreamPagedPost => Call("AddXStreamPagedPipelinePostBehavior", registration, withResponse: true),
				_ => throw new InvalidOperationException($"Unknown registration kind {registration.Kind}.")
			});
		}

		writer.Line();
		writer.Line("return services;");
		writer.Close();
		writer.Close();
		writer.Close();

		return writer.ToString();
	}

	private static string Call(string method, RegistrationInfo registration, bool withResponse) =>
		withResponse
			? $"services.{method}<{registration.RequestName}, {registration.ResponseName}, {registration.TypeName}>();"
			: $"services.{method}<{registration.RequestName}, {registration.TypeName}>();";

	private static string? EmitMediator(HandlersModel model)
	{
		(string Request, string Response)[] Pairs(Kind kind) =>
			[.. model.Registrations
				.Where(r => r.Kind == kind && r.BuiltInKind == BuiltInKind.None)
				.Select(static r => (r.RequestName, r.ResponseName))
				.Distinct()];

		(string Request, string Response)[] responsePairs = Pairs(Kind.Handler);
		(string Request, string Response)[] streamPairs = Pairs(Kind.StreamHandler);
		(string Request, string Response)[] pagedPairs = Pairs(Kind.StreamPagedHandler);

		if (responsePairs.Length == 0 && streamPairs.Length == 0 && pagedPairs.Length == 0)
		{
			return null;
		}

		const string Dispatch = "global::System.Handlers.MediatorDispatch";
		const string Token = "global::System.Threading.CancellationToken";
		string mediator = $"GeneratedMediator_{model.AssemblyId}";

		var writer = new SourceWriter();
		writer.Open("namespace System.Handlers.Generated");
		writer.Line("/// <summary>");
		writer.Line("/// A mediator that dispatches the request types handled in this assembly without a lookup, through the");
		writer.Line("/// same scoped paths as the built-in mediator, and every other request through the registered handlers.");
		writer.Line("/// </summary>");
		writer.Open($"internal sealed class {mediator} : global::System.Handlers.IMediator");
		writer.Line("private readonly global::System.IServiceProvider _provider;");
		writer.Line("private readonly global::System.Handlers.IRequestProvider _requestProvider;");
		writer.Line();
		writer.Line("/// <summary>Creates the mediator for the current scope.</summary>");
		writer.Open($"public {mediator}(global::System.IServiceProvider provider, global::System.Handlers.IRequestProvider requestProvider)");
		writer.Line("_provider = provider ?? throw new global::System.ArgumentNullException(nameof(provider));");
		writer.Line("_requestProvider = requestProvider ?? throw new global::System.ArgumentNullException(nameof(requestProvider));");
		writer.Close();
		writer.Line();

		writer.Line("/// <inheritdoc/>");
		writer.Line($"public global::System.Threading.Tasks.ValueTask SendAsync<TRequest>(TRequest request, {Token} cancellationToken = default)");
		writer.Indent().Line("where TRequest : class, global::System.Handlers.IRequest =>");
		writer.Line($"{Dispatch}.SendAsync(_provider, request, cancellationToken);").Outdent();
		writer.Line();

		writer.Line("/// <inheritdoc/>");
		writer.Line($"public global::System.Threading.Tasks.ValueTask<TResponse> SendAsync<TRequest, TResponse>(TRequest request, {Token} cancellationToken = default)");
		writer.Indent().Line("where TRequest : class, global::System.Handlers.IRequest<TResponse> =>");
		writer.Line($"{Dispatch}.SendAsync<TRequest, TResponse>(_provider, request, cancellationToken);").Outdent();
		writer.Line();

		writer.Line("/// <inheritdoc/>");
		writer.Open($"public global::System.Threading.Tasks.ValueTask<TResponse> SendAsync<TResponse>(global::System.Handlers.IRequest<TResponse> request, {Token} cancellationToken = default)");
		writer.Line("global::System.ArgumentNullException.ThrowIfNull(request);");
		writer.Line("global::System.Type requestType = request.GetType();");
		writer.Line();
		for (int i = 0; i < responsePairs.Length; i++)
		{
			(string request, string response) = responsePairs[i];
			writer.Open($"if (requestType == typeof({request}) && typeof(TResponse) == typeof({response}))");
			writer.Line($"global::System.Threading.Tasks.ValueTask<{response}> task{i} = {Dispatch}.SendAsync<{request}, {response}>(_provider, ({request})(object)request, cancellationToken);");
			writer.Line($"return global::System.Runtime.CompilerServices.Unsafe.As<global::System.Threading.Tasks.ValueTask<{response}>, global::System.Threading.Tasks.ValueTask<TResponse>>(ref task{i});");
			writer.Close();
			writer.Line();
		}

		writer.Line($"return {Dispatch}.SendAsync(_provider, _requestProvider, request, cancellationToken);");
		writer.Close();
		writer.Line();

		writer.Line("/// <inheritdoc/>");
		writer.Line($"public global::System.Collections.Generic.IAsyncEnumerable<TResponse> CreateStreamAsync<TRequest, TResponse>(TRequest request, {Token} cancellationToken = default)");
		writer.Indent().Line("where TRequest : class, global::System.Handlers.IStreamRequest<TResponse> =>");
		writer.Line($"{Dispatch}.CreateStreamAsync<TRequest, TResponse>(_provider, request, cancellationToken);").Outdent();
		writer.Line();

		EmitConvenience(
			writer,
			streamPairs,
			$"public global::System.Collections.Generic.IAsyncEnumerable<TResponse> CreateStreamAsync<TResponse>(global::System.Handlers.IStreamRequest<TResponse> request, {Token} cancellationToken = default)",
			"global::System.Collections.Generic.IAsyncEnumerable<TResponse>",
			$"{Dispatch}.CreateStreamAsync");
		writer.Line();

		writer.Line("/// <inheritdoc/>");
		writer.Line($"public global::System.Collections.Generic.IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TRequest, TResponse>(TRequest request, {Token} cancellationToken = default)");
		writer.Indent().Line("where TRequest : class, global::System.Handlers.IStreamPagedRequest<TResponse> =>");
		writer.Line($"{Dispatch}.CreateStreamPagedAsync<TRequest, TResponse>(_provider, request, cancellationToken);").Outdent();
		writer.Line();

		EmitConvenience(
			writer,
			pagedPairs,
			$"public global::System.Collections.Generic.IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TResponse>(global::System.Handlers.IStreamPagedRequest<TResponse> request, {Token} cancellationToken = default)",
			"global::System.Collections.Generic.IAsyncPagedEnumerable<TResponse>",
			$"{Dispatch}.CreateStreamPagedAsync");

		writer.Close();
		writer.Line();

		writer.Line("/// <summary>Registers the generated mediator.</summary>");
		writer.Open($"internal static class GeneratedMediatorRegistration_{model.AssemblyId}");
		writer.Line("/// <summary>");
		writer.Line("/// Registers the generated mediator as the <see cref=\"global::System.Handlers.IMediator\"/>, with the services the");
		writer.Line("/// built-in mediator registers (pipeline options, request provider).");
		writer.Line("/// </summary>");
		writer.Line("/// <param name=\"services\">The service collection.</param>");
		writer.Line("/// <returns>The service collection for chaining.</returns>");
		writer.Open("public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddMediator(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)");
		writer.Line("global::System.ArgumentNullException.ThrowIfNull(services);");
		writer.Line();
		writer.Line("global::Microsoft.Extensions.DependencyInjection.HandlerServiceCollectionExtensions.AddXMediator(services);");
		writer.Line();
		writer.Line("// An explicit choice: it replaces the mediator registered before, the built-in one included.");
		writer.Line("global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.Replace(");
		writer.Indent().Line("services,");
		writer.Line($"global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Scoped<global::System.Handlers.IMediator, {mediator}>());").Outdent();
		writer.Line();
		writer.Line("return services;");
		writer.Close();
		writer.Close();
		writer.Close();

		return writer.ToString();
	}

	private static void EmitConvenience(
		SourceWriter writer,
		(string Request, string Response)[] pairs,
		string signature,
		string returnType,
		string dispatch)
	{
		writer.Line("/// <inheritdoc/>");
		writer.Open(signature);
		writer.Line("global::System.ArgumentNullException.ThrowIfNull(request);");
		writer.Line("global::System.Type requestType = request.GetType();");
		writer.Line();
		foreach ((string request, string response) in pairs)
		{
			writer.Line($"if (requestType == typeof({request}) && typeof(TResponse) == typeof({response}))");
			writer.Indent().Line($"return ({returnType})(object){dispatch}<{request}, {response}>(_provider, ({request})(object)request, cancellationToken);").Outdent();
			writer.Line();
		}

		writer.Line($"return {dispatch}(_provider, _requestProvider, request, cancellationToken);");
		writer.Close();
	}

	private sealed record HandlersModel(string AssemblyId, EquatableArray<RegistrationInfo> Registrations);

	private sealed record RegistrationInfo(string TypeName, string RequestName, string ResponseName, Kind Kind, BuiltInKind BuiltInKind);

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
