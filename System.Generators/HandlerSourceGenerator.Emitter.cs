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
using System.Generators;
using System.Globalization;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace System.Handlers;

public sealed partial class HandlerSourceGenerator
{
	private static readonly DiagnosticDescriptor InaccessibleType = new(
		"XHG001",
		"Handler type not accessible from generated code",
		"'{0}' is not accessible from the generated registration and is not registered; make it internal or public",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor UnmatchedOpenBehavior = new(
		"XHG002",
		"Open-generic behavior matches no request",
		"'{0}' is not registered: no request of this assembly satisfies its shape and constraints",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor NoLocalHandler = new(
		"XHG003",
		"Request has no handler in this assembly",
		"'{0}' has no handler in this assembly: its behaviors are registered here, its handler must be registered by the assembly that declares it",
		"Usage",
		DiagnosticSeverity.Info,
		isEnabledByDefault: true);

	/// <summary>Writes the registration source from the collected models.</summary>
	private static class Emitter
	{
		private const string Extensions = "global::Microsoft.Extensions.DependencyInjection.HandlerServiceCollectionExtensions";
		private const string ServiceCollection = "global::Microsoft.Extensions.DependencyInjection.IServiceCollection";
		private const string Behaviors = "global::System.Handlers.HandlerBehaviors";
		private const string AspNetCoreExtensions = "global::Microsoft.Extensions.DependencyInjection.AspNetCoreBehaviorServiceCollectionExtensions";

		public static void Emit(SourceProductionContext context, string assemblyName, ImmutableArray<TypeModel> types, BuiltInAvailability availability)
		{
			var requests = new Dictionary<string, RequestModel>(StringComparer.Ordinal);
			var services = new List<ServiceModel>();
			var openBehaviors = new List<OpenBehaviorModel>();

			foreach (TypeModel type in types)
			{
				if (type.Inaccessible is { } hidden)
				{
					context.ReportDiagnostic(Diagnostic.Create(InaccessibleType, hidden.ToLocation(), type.Name));
					continue;
				}

				foreach (RequestModel request in type.Requests.Items)
				{
					// The declared form carries the location; any other form of the same request is equivalent.
					if (!requests.TryGetValue(request.Key, out RequestModel? known) || (known.Declaration is null && request.Declaration is not null))
					{
						requests[request.Key] = request;
					}
				}

				services.AddRange(type.Services.Items);
				openBehaviors.AddRange(type.OpenBehaviors.Items);
			}

			if (services.Count == 0 && openBehaviors.Count == 0)
			{
				return;
			}

			foreach (OpenBehaviorModel openBehavior in openBehaviors.Distinct())
			{
				int closed = 0;

				foreach (RequestModel request in requests.Values.OrderBy(request => request.Key, StringComparer.Ordinal))
				{
					if (TryClose(openBehavior, request) is { } implementation)
					{
						services.Add(new ServiceModel(openBehavior.Kind, request, implementation, openBehavior.Location));
						closed++;
					}
				}

				if (closed == 0)
				{
					context.ReportDiagnostic(Diagnostic.Create(UnmatchedOpenBehavior, openBehavior.Location?.ToLocation() ?? Location.None, openBehavior.Name));
				}
			}

			string name = Identifiers.Assembly(assemblyName);
			var source = new Source();
			WriteHeader(source, name, assemblyName);

			var preBehaviorsWritten = new HashSet<string>(StringComparer.Ordinal);

			foreach (IGrouping<string, ServiceModel> group in services
				.Distinct()
				.GroupBy(service => service.Request.Key, StringComparer.Ordinal)
				.OrderBy(group => group.Key, StringComparer.Ordinal))
			{
				RequestModel request = requests.TryGetValue(group.Key, out RequestModel? declared) ? declared : group.First().Request;
				ServiceModel[] ordered = [.. group.OrderBy(service => service.Kind).ThenBy(service => service.Location?.Path, StringComparer.Ordinal).ThenBy(service => service.Location?.Span.Start ?? 0)];

				source.Line();
				source.Line($"// {request.Request.Name}{(request.Response is { } response ? " -> " + response.Name : string.Empty)} ({request.Shape})");

				foreach (ServiceModel service in ordered)
				{
					if (service.Kind == ServiceKind.PreBehavior && !preBehaviorsWritten.Add(request.Request.Name + "|" + service.Implementation))
					{
						continue;
					}

					source.Line(Call(MethodOf(service.Kind, request.Shape), request, service.Implementation));
				}

				if (!ordered.Any(service => service.Kind == ServiceKind.Handler))
				{
					context.ReportDiagnostic(Diagnostic.Create(
						NoLocalHandler,
						request.Declaration?.ToLocation() ?? ordered[0].Location?.ToLocation() ?? Location.None,
						request.Request.Name));
				}
			}

			WriteBuiltIns(source, requests.Values.OrderBy(request => request.Key, StringComparer.Ordinal), availability);
			WriteFooter(source, name);

			context.AddSource($"{name}HandlerRegistrations.g.cs", source.ToString());
		}

		/// <summary>The closed behavior type, when <paramref name="request"/> satisfies the behavior's shape and constraints.</summary>
		private static string? TryClose(OpenBehaviorModel behavior, RequestModel request)
		{
			ImmutableArray<TypeParameterModel> parameters = behavior.Parameters.Items;

			// A pre-behavior serves every shape with one type parameter; the others serve their own shape, with one
			// type parameter for a void request and two otherwise.
			if (behavior.Kind != ServiceKind.PreBehavior
				&& (behavior.Shape != request.Shape || parameters.Length != (request.Response is null ? 1 : 2)))
			{
				return null;
			}

			TypeArgument[] arguments = request.Response is { } response && parameters.Length == 2
				? [request.Request, response]
				: [request.Request];
			string[] names = [.. arguments.Select(argument => argument.Name)];

			for (int i = 0; i < parameters.Length; i++)
			{
				if (i >= arguments.Length || !Satisfies(parameters[i], arguments[i], names))
				{
					return null;
				}
			}

			return string.Format(CultureInfo.InvariantCulture, behavior.Template, names);
		}

		private static bool Satisfies(TypeParameterModel parameter, TypeArgument argument, string[] names) =>
			(!parameter.ReferenceType || argument.IsReferenceType)
			&& (!parameter.ValueType || argument.IsValueType)
			&& (!parameter.Constructor || argument.HasParameterlessConstructor)
			&& parameter.Types.Items.All(constraint =>
				argument.ConvertibleTo.Items.Contains(string.Format(CultureInfo.InvariantCulture, constraint, names), StringComparer.Ordinal));

		private static string MethodOf(ServiceKind kind, RequestShape shape) =>
			(kind, shape) switch
			{
				(ServiceKind.Handler, RequestShape.Stream) => "AddXStreamRequestHandler",
				(ServiceKind.Handler, RequestShape.Paged) => "AddXStreamPagedRequestHandler",
				(ServiceKind.Handler, _) => "AddXRequestHandler",
				(ServiceKind.PreBehavior, _) => "AddXPipelinePreBehavior",
				(ServiceKind.Behavior, RequestShape.Stream) => "AddXStreamPipelineBehavior",
				(ServiceKind.Behavior, RequestShape.Paged) => "AddXStreamPagedPipelineBehavior",
				(ServiceKind.Behavior, _) => "AddXPipelineBehavior",
				(ServiceKind.PostBehavior, RequestShape.Stream) => "AddXStreamPipelinePostBehavior",
				(ServiceKind.PostBehavior, RequestShape.Paged) => "AddXStreamPagedPipelinePostBehavior",
				(ServiceKind.PostBehavior, _) => "AddXPipelinePostBehavior",
				(ServiceKind.ExceptionHandler, RequestShape.Stream) => "AddXStreamRequestHandlerException",
				(ServiceKind.ExceptionHandler, RequestShape.Paged) => "AddXStreamPagedRequestHandlerException",
				_ => "AddXRequestHandlerException",
			};

		private static string Call(string method, RequestModel request, string? implementation = null, string extensions = Extensions)
		{
			var arguments = new List<string> { request.Request.Name };

			// A pre-behavior is registered by request only, whatever the shape.
			if (request.Response is { } response && method != "AddXPipelinePreBehavior")
			{
				arguments.Add(response.Name);
			}

			if (implementation is not null)
			{
				arguments.Add(implementation);
			}

			return $"{extensions}.{method}<{string.Join(", ", arguments)}>(services);";
		}

		private static void WriteBuiltIns(Source source, IEnumerable<RequestModel> requests, BuiltInAvailability availability)
		{
			RequestModel[] all = [.. requests];

			WriteBuiltIn(source, "Exception", all, static _ => true, static shape => shape switch
			{
				RequestShape.Stream => "AddXStreamExceptionBehavior",
				RequestShape.Paged => "AddXStreamPagedExceptionBehavior",
				_ => "AddXExceptionBehavior",
			});

			WriteBuiltIn(source, "Authorization", all, static request => request.IsAuthorized, static shape => shape switch
			{
				RequestShape.Stream => "AddXStreamAuthorizationBehavior",
				RequestShape.Paged => "AddXStreamPagedAuthorizationBehavior",
				_ => "AddXAuthorizationBehavior",
			});

			WriteBuiltIn(
				source,
				"Caching",
				all,
				static request => request.IsCacheable && request.Shape is RequestShape.Void or RequestShape.Response,
				static _ => "AddXCachingBehavior");

			if (!availability.AspNetCore)
			{
				return;
			}

			// The AspNetCore.Net behaviors take response requests of a reference type (their constraints).
			WriteBuiltIn(
				source,
				"Validation",
				all,
				static request => request.IsValidated && request.Shape == RequestShape.Response && !request.Request.IsValueType,
				static _ => "AddXValidationBehavior",
				AspNetCoreExtensions);

			WriteBuiltIn(
				source,
				"DataUnitOfWork",
				all,
				static request => request.IsTransactional && request.Shape == RequestShape.Response && !request.Request.IsValueType,
				static _ => "AddXDataUnitOfWorkBehavior",
				AspNetCoreExtensions);
		}

		private static void WriteBuiltIn(
			Source source,
			string flag,
			RequestModel[] requests,
			Func<RequestModel, bool> applies,
			Func<RequestShape, string> method,
			string extensions = Extensions)
		{
			RequestModel[] selected = [.. requests.Where(applies)];

			if (selected.Length == 0)
			{
				return;
			}

			source.Line();
			source.Line($"if ((behaviors & {Behaviors}.{flag}) != 0)");
			source.Line("{");
			source.Indent++;

			foreach (RequestModel request in selected)
			{
				source.Line(Call(method(request.Shape), request, implementation: null, extensions));
			}

			source.Indent--;
			source.Line("}");
		}

		private static void WriteHeader(Source source, string name, string assemblyName)
		{
			string version = typeof(HandlerSourceGenerator).Assembly.GetName().Version?.ToString() ?? "0.0.0.0";

			source.Line("// <auto-generated/>");
			source.Line("#nullable enable");
			source.Line();
			source.Line("namespace System.Handlers.Generated");
			source.Line("{");
			source.Indent++;
			source.Line("/// <summary>");
			source.Line($"/// Registers the request handlers and pipeline behaviors declared in the {Escape(assemblyName)} assembly.");
			source.Line("/// </summary>");
			source.Line($"[global::System.CodeDom.Compiler.GeneratedCode(\"Xpandables.Generators.HandlerSourceGenerator\", \"{version}\")]");
			source.Line($"public static class {name}HandlerRegistrations");
			source.Line("{");
			source.Indent++;
			source.Line("/// <summary>");
			source.Line($"/// Registers the request handlers, pipeline behaviors and exception handlers of the {Escape(assemblyName)} assembly with");
			source.Line("/// closed types, and the selected built-in behaviors for each of its requests.");
			source.Line("/// </summary>");
			source.Line("/// <param name=\"services\">The service collection.</param>");
			source.Line("/// <param name=\"behaviors\">The built-in behaviors to register for each request of the assembly.</param>");
			source.Line("/// <returns>The service collection.</returns>");
			source.Line($"public static {ServiceCollection} AddX{name}Handlers(");
			source.Indent++;
			source.Line($"this {ServiceCollection} services,");
			source.Line($"{Behaviors} behaviors = {Behaviors}.None)");
			source.Indent--;
			source.Line("{");
			source.Indent++;
			source.Line("global::System.ArgumentNullException.ThrowIfNull(services);");
		}

		private static void WriteFooter(Source source, string name)
		{
			source.Line();
			source.Line("return services;");
			source.Indent--;
			source.Line("}");
			source.Indent--;
			source.Line("}");
			source.Line();
			source.Line("internal static class ServiceCollectionGeneratedHandlerExtensions");
			source.Line("{");
			source.Indent++;
			source.Line($"[global::System.Obsolete(\"Use {name}HandlerRegistrations.AddX{name}Handlers(HandlerBehaviors).\")]");
			source.Line($"internal static {ServiceCollection} AddXHandlersGenerated(this {ServiceCollection} services) =>");
			source.Line($"    {name}HandlerRegistrations.AddX{name}Handlers(services);");
			source.Indent--;
			source.Line("}");
			source.Line();
			source.Line("internal static class GeneratedMediatorRegistration");
			source.Line("{");
			source.Indent++;
			source.Line("[global::System.Obsolete(\"Use AddXMediator(); the generated mediator is no longer emitted.\")]");
			source.Line($"internal static {ServiceCollection} AddMediator(this {ServiceCollection} services) =>");
			source.Line($"    {Extensions}.AddXMediator(services);");
			source.Indent--;
			source.Line("}");
			source.Indent--;
			source.Line("}");
		}

		private static string Escape(string text) =>
			text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

		/// <summary>Four-space indented lines ending with CRLF.</summary>
		private sealed class Source
		{
			private readonly StringBuilder _builder = new();

			public int Indent { get; set; }

			public void Line(string text = "")
			{
				if (text.Length > 0)
				{
					_builder.Append(' ', Indent * 4).Append(text);
				}

				_builder.Append("\r\n");
			}

			public override string ToString() => _builder.ToString();
		}
	}
}
