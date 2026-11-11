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
using System.Security;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace System.Handlers;

public sealed partial class HandlerSourceGenerator
{
	private static readonly DiagnosticDescriptor InaccessibleType = new(
		"XHG001",
		"Handler type cannot be referenced by generated code",
		"'{0}' cannot be referenced by the generated registration and is not registered: {1}",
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

	private static readonly DiagnosticDescriptor UnservedMarker = new(
		"XHG004",
		"Request marker that no behavior serves",
		"'{0}' implements {1}, which no built-in behavior applies to a {2} request: it is not applied",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor MissingBehaviorPackage = new(
		"XHG005",
		"Request marker whose behavior is not referenced",
		"'{0}', declared in {2}, implements {1}, whose behavior is in Xpandables.AspNetCore.Net, which this "
			+ "application does not reference: add a reference to Xpandables.AspNetCore.Net",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor DuplicateHandler = new(
		"XHG006",
		"Request has two handlers",
		"'{0}' is a second handler of '{1}', already handled by '{2}' in this assembly: a request has one handler",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor IdempotentWithoutUnitOfWork = new(
		"XHG007",
		"Idempotent request without a unit of work",
		"'{0}' implements IIdempotentRequest but not IRequiresDataUnitOfWork: its response must be stored in the "
			+ "transaction of the handler's writes",
		"Usage",
		DiagnosticSeverity.Error,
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
		private const string AspNetCoreExtensions = "global::Microsoft.Extensions.DependencyInjection.AspNetCoreBehaviorServiceCollectionExtensions";

		internal static string MetadataName(string assemblyName) =>
			"System.Handlers.Generated." + Identifiers.Assembly(assemblyName) + "HandlerRegistrations";

		public static void Emit(
			SourceProductionContext context,
			string assemblyName,
			EquatableArray<string> colliding,
			ImmutableArray<TypeModel> types,
			BuiltInAvailability availability)
		{
			var requests = new Dictionary<string, RequestModel>(StringComparer.Ordinal);
			var services = new List<ServiceModel>();
			var openBehaviors = new List<OpenBehaviorModel>();

			foreach (TypeModel type in types)
			{
				if (type.Inaccessible is { } hidden)
				{
					context.ReportDiagnostic(Diagnostic.Create(InaccessibleType, hidden.ToLocation(), type.Name, type.InaccessibleReason));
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

			var looseReported = new HashSet<string>(StringComparer.Ordinal);
			var missingReported = new HashSet<string>(StringComparer.Ordinal);
			foreach (RequestModel request in requests.Values.OrderBy(request => request.Key, StringComparer.Ordinal))
			{
				string display = Display(request.Request.Name);

				ServiceModel? handler = services.FirstOrDefault(service =>
					service.Kind == ServiceKind.Handler && service.Request.Key == request.Key);

				// The parser never models a struct declaration, so the assembly declaring a value-type request cannot
				// report it: the assembly that handles it does, at the handler, even when it is declared elsewhere.
				LocationInfo? declared =
					request.Declaration ?? (request.Request.IsValueType ? handler?.Location : null);
				string[] unserved = [.. Unserved(request)];
				if (declared is not null)
				{
					foreach (string marker in unserved)
					{
						context.ReportDiagnostic(Diagnostic.Create(
							UnservedMarker,
							declared.ToLocation(),
							display,
							marker,
							request.Request.IsValueType
								? "value-type"
								: request.Shape == RequestShape.Paged ? "paged" : "stream"));
					}
				}

				// The behavior stores the response in the transaction of the handler's writes: without a unit of work
				// it is not applied. A request the behavior cannot serve at all is already XHG004. Reported once per
				// type, whatever the number of its shapes.
				if (request.Declaration is { } loose
					&& request.IsIdempotent
					&& !request.IsTransactional
					&& !unserved.Contains("IIdempotentRequest")
					&& looseReported.Add(request.Request.Name))
				{
					context.ReportDiagnostic(
						Diagnostic.Create(IdempotentWithoutUnitOfWork, loose.ToLocation(), display));
				}

				// An application that handles a marked request without Xpandables.AspNetCore.Net would run it
				// unprotected. A library may: the application that references the package closes the behaviors of
				// its requests.
				if (availability.Application && !availability.AspNetCore && handler is not null)
				{
					// A request declared elsewhere is reported where this application handles it.
					Location location = (request.Declaration ?? handler.Location)?.ToLocation() ?? Location.None;
					ReportMissingPackage(context, missingReported, request, location);
				}
			}

			// The same application registers the handlers of its libraries: their marked requests would run
			// unprotected too. Reported once per request type and marker, without a location in this compilation.
			if (availability.Application && !availability.AspNetCore)
			{
				foreach (RequestModel imported in availability.Imported.Items.OrderBy(
					static request => request.Key,
					StringComparer.Ordinal))
				{
					ReportMissingPackage(context, missingReported, imported, Location.None);
				}
			}

			// The requests the AspNetCore.Net behaviors are closed for: this assembly's, and those of the referenced
			// libraries that cannot name the behaviors.
			var builtInRequests = new Dictionary<string, RequestModel>(requests, StringComparer.Ordinal);
			if (availability.AspNetCore)
			{
				foreach (RequestModel imported in availability.Imported.Items)
				{
					if (!builtInRequests.ContainsKey(imported.Key))
					{
						builtInRequests[imported.Key] = imported;
					}
				}
			}

			if (services.Count == 0 && openBehaviors.Count == 0 && builtInRequests.Count == requests.Count)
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
						services.Add(new ServiceModel(openBehavior.Kind, request, implementation, openBehavior.Location, openBehavior.SuppressedIds));
						closed++;
					}
				}

				if (closed == 0)
				{
					context.ReportDiagnostic(Diagnostic.Create(UnmatchedOpenBehavior, openBehavior.Location?.ToLocation() ?? Location.None, openBehavior.Name));
				}
			}

			GeneratedNames.Report(context, MetadataName(assemblyName), colliding);

			// A written type may be [Obsolete] (warning form), carry a DiagnosticId, or be [Experimental]: the file disables
			// the ids they raise (see Usage.SuppressedIds).
			IEnumerable<string> suppressed = services.SelectMany(static service => service.SuppressedIds.Items)
				.Concat(openBehaviors.SelectMany(static behavior => behavior.SuppressedIds.Items))
				.Concat(builtInRequests.Values.SelectMany(static request =>
					request.Request.SuppressedIds.Items.Concat(request.Response?.SuppressedIds.Items ?? [])))
				.Concat(services.SelectMany(static service =>
					service.Request.Request.SuppressedIds.Items.Concat(service.Request.Response?.SuppressedIds.Items ?? [])));

			string name = Identifiers.Assembly(assemblyName);
			var source = new Source();
			WriteHeader(source, name, assemblyName, suppressed);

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

				ServiceModel? firstHandler = null;

				foreach (ServiceModel service in ordered)
				{
					if (service.Kind == ServiceKind.PreBehavior && !preBehaviorsWritten.Add(request.Request.Name + "|" + service.Implementation))
					{
						continue;
					}

					if (service.Kind == ServiceKind.Handler)
					{
						if (firstHandler is not null)
						{
							// Ordered by file and position: the later declaration is the second handler.
							context.ReportDiagnostic(Diagnostic.Create(
								DuplicateHandler,
								service.Location?.ToLocation() ?? Location.None,
								Display(service.Implementation),
								Display(request.Request.Name),
								Display(firstHandler.Implementation)));
							continue;
						}

						firstHandler = service;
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

			WriteBuiltIns(
				source,
				requests.Values.OrderBy(request => request.Key, StringComparer.Ordinal),
				builtInRequests.Values.OrderBy(request => request.Key, StringComparer.Ordinal),
				availability);
			WriteFooter(source);

			context.AddSource($"{name}HandlerRegistrations.g.cs", source.ToString());
		}

		private static string Display(string name) => name.Replace("global::", string.Empty);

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
			&& (!parameter.ValueType || (argument.IsValueType && argument.IsNonNullable))
			&& (!parameter.NotNull || argument.IsNonNullable)
			&& (!parameter.Unmanaged || argument.IsUnmanaged)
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

		private static void WriteBuiltIns(
			Source source,
			IEnumerable<RequestModel> requests,
			IEnumerable<RequestModel> aspNetCoreRequests,
			BuiltInAvailability availability)
		{
			RequestModel[] all = [.. requests];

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

			// The AspNetCore.Net behaviors take requests of a reference type (their constraints): validation for every
			// shape, unit of work and idempotency for the void and response requests (a transaction cannot span a
			// lazily enumerated stream: XHG004).
			RequestModel[] marked = [.. aspNetCoreRequests];

			WriteBuiltIn(
				source,
				"Validation",
				marked,
				static request => request.IsValidated && !request.Request.IsValueType,
				static shape => shape switch
				{
					RequestShape.Stream => "AddXStreamValidationBehavior",
					RequestShape.Paged => "AddXStreamPagedValidationBehavior",
					_ => "AddXValidationBehavior",
				},
				AspNetCoreExtensions);

			WriteBuiltIn(
				source,
				"Unit of work",
				marked,
				static request => request.IsTransactional && !request.Request.IsValueType && request.Shape is RequestShape.Void or RequestShape.Response,
				static _ => "AddXDataUnitOfWorkBehavior",
				AspNetCoreExtensions);

			WriteBuiltIn(
				source,
				"Idempotency",
				marked,
				static request => ServesIdempotency(request) && request.IsTransactional,
				static _ => "AddXIdempotencyBehavior",
				AspNetCoreExtensions);

			// One setter per request type, whatever the number of its shapes.
			var keyedNames = new HashSet<string>(StringComparer.Ordinal);
			RequestModel[] keyed = [.. marked.Where(request =>
				ServesIdempotency(request)
				&& request.IsTransactional
				&& request.IdempotencyKeySetter is not null
				&& keyedNames.Add(request.Request.Name))];
			if (keyed.Length > 0)
			{
				source.Line();
				source.Line("// Idempotency-Key header: how the endpoint filter sets each settable key");

				foreach (RequestModel request in keyed)
				{
					string setKey = request.IdempotencyKeySetter == "with"
						? "static (request, key) => request with { IdempotencyKey = key }"
						: "static (request, key) => { request.IdempotencyKey = key; return request; }";
					source.Line(
						$"{AspNetCoreExtensions}.AddXIdempotencyKey<{request.Request.Name}>(services, {setKey});");
				}
			}
		}

		/// <summary>
		/// Whether the idempotency behavior applies to the shape of <paramref name="request"/>: a reference type (its
		/// constraint) without a response or with one (a stream has no transaction to store its response in: XHG004).
		/// It is closed only with a unit of work (XHG007).
		/// </summary>
		private static bool ServesIdempotency(RequestModel request) =>
			request.IsIdempotent
			&& !request.Request.IsValueType
			&& request.Shape is RequestShape.Void or RequestShape.Response;

		/// <summary>
		/// The markers of <paramref name="request"/> whose behaviors are in Xpandables.AspNetCore.Net and apply to its
		/// shape (the rules of <c>WriteBuiltIns</c>).
		/// </summary>
		private static IEnumerable<string> AspNetCoreMarkers(RequestModel request)
		{
			if (request.IsValidated && !request.Request.IsValueType)
			{
				yield return "IRequiresValidation";
			}

			if (request.IsTransactional
				&& !request.Request.IsValueType
				&& request.Shape is RequestShape.Void or RequestShape.Response)
			{
				yield return "IRequiresDataUnitOfWork";
			}

			// Without a unit of work the reference would not apply it either: that is XHG007.
			if (ServesIdempotency(request) && request.IsTransactional)
			{
				yield return "IIdempotentRequest";
			}
		}

		/// <summary>
		/// Reports XHG005 for each marker of <paramref name="request"/> whose behavior is in AspNetCore.Net, once per
		/// request type and marker whatever the number of its shapes.
		/// </summary>
		private static void ReportMissingPackage(
			SourceProductionContext context,
			HashSet<string> reported,
			RequestModel request,
			Location location)
		{
			foreach (string missing in AspNetCoreMarkers(request))
			{
				if (reported.Add(request.Request.Name + "|" + missing))
				{
					context.ReportDiagnostic(Diagnostic.Create(
						MissingBehaviorPackage,
						location,
						Display(request.Request.Name),
						missing,
						request.Assembly));
				}
			}
		}

		/// <summary>The markers of <paramref name="request"/> that no built-in behavior serves.</summary>
		private static IEnumerable<string> Unserved(RequestModel request)
		{
			if (request.IsCacheable && request.Shape is RequestShape.Stream or RequestShape.Paged)
			{
				yield return "ICacheableRequest";
			}

			if (request.IsTransactional
				&& (request.Request.IsValueType || request.Shape is RequestShape.Stream or RequestShape.Paged))
			{
				yield return "IRequiresDataUnitOfWork";
			}

			if (request.IsValidated && request.Request.IsValueType)
			{
				yield return "IRequiresValidation";
			}

			if (request.IsIdempotent && !ServesIdempotency(request))
			{
				yield return "IIdempotentRequest";
			}
		}

		private static void WriteBuiltIn(
			Source source,
			string name,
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
			source.Line($"// {name}: every request carrying the marker");

			foreach (RequestModel request in selected)
			{
				source.Line(Call(method(request.Shape), request, implementation: null, extensions));
			}
		}

		private static void WriteHeader(Source source, string name, string assemblyName, IEnumerable<string> suppressed)
		{
			source.Raw(GeneratedText.Header(suppressed));
			source.Line();
			source.Line("namespace System.Handlers.Generated");
			source.Line("{");
			source.Indent++;
			source.Line("/// <summary>");
			source.Line($"/// Registers the request handlers and pipeline behaviors declared in the {SecurityElement.Escape(assemblyName)} assembly.");
			source.Line("/// </summary>");
			source.Line(GeneratedText.GeneratedCodeAttribute);
			source.Line($"public static class {name}HandlerRegistrations");
			source.Line("{");
			source.Indent++;
			source.Line("/// <summary>");
			source.Line($"/// Registers the request handlers, pipeline behaviors and exception handlers of the {SecurityElement.Escape(assemblyName)} assembly with");
			source.Line("/// closed types, and for each of its requests the built-in behaviors its markers ask for.");
			source.Line("/// Calling it again registers nothing more.");
			source.Line("/// </summary>");
			source.Line("/// <param name=\"services\">The service collection.</param>");
			source.Line("/// <returns>The service collection.</returns>");
			source.Line($"public static {ServiceCollection} AddX{name}Handlers(this {ServiceCollection} services)");
			source.Line("{");
			source.Indent++;
			source.Line("global::System.ArgumentNullException.ThrowIfNull(services);");
		}

		private static void WriteFooter(Source source)
		{
			source.Line();
			source.Line("return services;");
			source.Indent--;
			source.Line("}");
			source.Indent--;
			source.Line("}");
			source.Indent--;
			source.Line("}");
		}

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

			public void Raw(string text) => _builder.Append(text);

			public override string ToString() => _builder.ToString();
		}
	}
}
