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
using System.Threading;

using Microsoft.CodeAnalysis;

namespace System.Handlers;

public sealed partial class HandlerSourceGenerator
{
	/// <summary>Turns one class or record declaration into the value-equatable <see cref="TypeModel"/>.</summary>
	private static class Parser
	{
		private static readonly SymbolDisplayFormat NameFormat = SymbolDisplayFormat.FullyQualifiedFormat
			.AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

		public static TypeModel? Parse(GeneratorSyntaxContext context, CancellationToken cancellationToken)
		{
			// Without the handler contracts (Xpandables.Handlers not referenced) no class can be a handler; the assembly
			// that declares them (Xpandables.Handlers itself, whose open built-in behaviors are closed by the applications)
			// registers nothing: nothing to parse.
			Compilation compilation = context.SemanticModel.Compilation;
			if (compilation.GetTypeByMetadataName("System.Handlers.IRequestHandler`1") is not { } contracts
				|| SymbolEqualityComparer.Default.Equals(contracts.ContainingAssembly, compilation.Assembly))
			{
				return null;
			}

			if (context.SemanticModel.GetDeclaredSymbol(context.Node, cancellationToken) is not INamedTypeSymbol { TypeKind: TypeKind.Class } type)
			{
				return null;
			}

			if (!Pipeline.IsFirstCandidate(type, context.Node, Pipeline.IsClassWithBaseList, cancellationToken)
				|| Usage.IsExcludedFromRegistration(type))
			{
				return null;
			}

			LocationInfo? location = LocationInfo.From(type.Locations.FirstOrDefault());
			bool concrete = !type.IsAbstract && !type.IsStatic;
			bool open = type.TypeParameters.Length > 0;

			// IsGenericType is true for a type with type parameters or inside one: generated code cannot name a type
			// nested in an open generic type.
			bool insideGeneric = type.ContainingType?.IsGenericType ?? false;

			ImmutableArray<RequestModel>.Builder requests = ImmutableArray.CreateBuilder<RequestModel>();
			ImmutableArray<ServiceModel>.Builder services = ImmutableArray.CreateBuilder<ServiceModel>();
			ImmutableArray<OpenBehaviorModel>.Builder openBehaviors = ImmutableArray.CreateBuilder<OpenBehaviorModel>();

			if (concrete && !open && !insideGeneric)
			{
				// A request generated code cannot name (a private nested record, say) is never referenced.
				requests.AddRange(RequestsOf(type, location, compilation).Where(IsAccessible));
			}

			bool hidden = false;

			foreach (INamedTypeSymbol contract in type.AllInterfaces)
			{
				cancellationToken.ThrowIfCancellationRequested();

				if (!concrete || !TryClassify(contract, out ServiceKind kind, out RequestShape? shape))
				{
					continue;
				}

				if (insideGeneric)
				{
					hidden = true;
					continue;
				}

				if (open)
				{
					// The AspNetCore.Net behaviors are built-ins: the generated registration closes them per marked
					// request, never as application open behaviors.
					if (IsBuiltInBehavior(type))
					{
						continue;
					}

					if (TryOpenBehavior(type, contract, kind, shape, location) is { } openBehavior)
					{
						openBehaviors.Add(openBehavior);
					}

					continue;
				}

				ITypeSymbol requestType = contract.TypeArguments[0];
				ITypeSymbol? responseType = contract.TypeArguments.Length > 1 ? contract.TypeArguments[1] : null;
				RequestModel? request = RequestFor(requestType, responseType, shape, compilation);

				if (request is not null && !IsAccessible(request))
				{
					hidden = true;
				}
				else if (request is not null)
				{
					requests.Add(request);
					services.Add(new ServiceModel(kind, request, Format(type), location, Usage.SuppressedIds(type)));
				}
			}

			if (services.Count == 0 && openBehaviors.Count == 0 && requests.Count == 0 && !hidden)
			{
				return null;
			}

			string name = type.ToDisplayString(NameFormat);
			bool provides = hidden || services.Count > 0 || openBehaviors.Count > 0;

			// Why generated code cannot reference the type, the first reason that applies; null when it can.
			string? hiddenReason =
				insideGeneric && hidden ? "it is nested in a generic type; move it out"
				: provides && Usage.IsErrorObsolete(type) ? "it is [Obsolete] as an error, which generated code cannot reference"
				: provides && !Reachability.IsReachable(type, compilation) ? "make it internal or public"
				: hidden ? "its request or response type cannot be referenced by generated code (not accessible, or [Obsolete] as an error)"
				: null;

			if (hiddenReason is not null)
			{
				return new TypeModel(name, default, default, default, location, hiddenReason);
			}

			return new TypeModel(
				name,
				new EquatableArray<RequestModel>(requests.ToImmutable()),
				new EquatableArray<ServiceModel>(services.ToImmutable()),
				new EquatableArray<OpenBehaviorModel>(openBehaviors.ToImmutable()),
				null);
		}

		/// <summary>Classifies a pipeline interface; <paramref name="shape"/> is null when the request decides it.</summary>
		private static bool TryClassify(INamedTypeSymbol contract, out ServiceKind kind, out RequestShape? shape)
		{
			(kind, shape) = (default, null);

			if (!contract.IsGenericType || !IsHandlersNamespace(contract.ContainingNamespace))
			{
				return false;
			}

			(ServiceKind Kind, RequestShape? Shape)? match = contract.MetadataName switch
			{
				"IRequestHandler`1" => (ServiceKind.Handler, RequestShape.Void),
				"IRequestHandler`2" => (ServiceKind.Handler, RequestShape.Response),
				"IStreamRequestHandler`2" => (ServiceKind.Handler, RequestShape.Stream),
				"IStreamPagedRequestHandler`2" => (ServiceKind.Handler, RequestShape.Paged),
				"IPipelinePreBehavior`1" => (ServiceKind.PreBehavior, null),
				"IPipelineBehavior`1" => (ServiceKind.Behavior, RequestShape.Void),
				"IPipelineBehavior`2" => (ServiceKind.Behavior, RequestShape.Response),
				"IStreamPipelineBehavior`2" => (ServiceKind.Behavior, RequestShape.Stream),
				"IStreamPagedPipelineBehavior`2" => (ServiceKind.Behavior, RequestShape.Paged),
				"IPipelinePostBehavior`1" => (ServiceKind.PostBehavior, RequestShape.Void),
				"IPipelinePostBehavior`2" => (ServiceKind.PostBehavior, RequestShape.Response),
				"IStreamPipelinePostBehavior`2" => (ServiceKind.PostBehavior, RequestShape.Stream),
				"IStreamPagedPipelinePostBehavior`2" => (ServiceKind.PostBehavior, RequestShape.Paged),
				"IRequestHandlerException`1" => (ServiceKind.ExceptionHandler, RequestShape.Void),
				"IRequestHandlerException`2" => (ServiceKind.ExceptionHandler, null),
				_ => null,
			};

			if (match is not { } found)
			{
				return false;
			}

			(kind, shape) = found;
			return true;
		}

		/// <summary>
		/// The request model of a closed service. A pre-behavior serves the request's first shape; an exception handler
		/// with a response serves the request's stream, paged or response shape with that item type.
		/// </summary>
		private static RequestModel? RequestFor(ITypeSymbol requestType, ITypeSymbol? responseType, RequestShape? shape, Compilation compilation)
		{
			if (requestType is ITypeParameterSymbol || requestType.TypeKind == TypeKind.Error)
			{
				return null;
			}

			if (shape is { } known)
			{
				return CreateRequest(requestType, known, responseType, null, compilation);
			}

			foreach ((RequestShape candidate, ITypeSymbol? item) in ShapesOf(requestType))
			{
				if (responseType is null || (item is not null && SymbolEqualityComparer.Default.Equals(item, responseType)))
				{
					return CreateRequest(requestType, candidate, item, null, compilation);
				}
			}

			return responseType is null ? null : CreateRequest(requestType, RequestShape.Response, responseType, null, compilation);
		}

		private static IEnumerable<RequestModel> RequestsOf(INamedTypeSymbol type, LocationInfo? location, Compilation compilation)
		{
			foreach ((RequestShape shape, ITypeSymbol? response) in ShapesOf(type))
			{
				yield return CreateRequest(type, shape, response, location, compilation);
			}
		}

		private static IEnumerable<(RequestShape Shape, ITypeSymbol? Response)> ShapesOf(ITypeSymbol requestType)
		{
			foreach (INamedTypeSymbol contract in requestType.AllInterfaces)
			{
				if (!IsHandlersNamespace(contract.ContainingNamespace))
				{
					continue;
				}

				switch (contract.MetadataName)
				{
					case "IRequest":
						yield return (RequestShape.Void, null);
						break;
					case "IRequest`1":
						yield return (RequestShape.Response, contract.TypeArguments[0]);
						break;
					case "IStreamRequest`1":
						yield return (RequestShape.Stream, contract.TypeArguments[0]);
						break;
					case "IStreamPagedRequest`1":
						yield return (RequestShape.Paged, contract.TypeArguments[0]);
						break;
				}
			}
		}

		private static RequestModel CreateRequest(
			ITypeSymbol requestType,
			RequestShape shape,
			ITypeSymbol? responseType,
			LocationInfo? declaration,
			Compilation compilation)
		{
			bool idempotent = Implements(requestType, IdempotentRequest);

			return new(
				shape,
				Argument(requestType, compilation),
				shape == RequestShape.Void || responseType is null ? null : Argument(responseType, compilation),
				Implements(requestType, "System.Handlers.IAuthorizedRequest"),
				Implements(requestType, "System.Handlers.ICacheableRequest"),
				Implements(requestType, RequiresValidation),
				Implements(requestType, RequiresDataUnitOfWork),
				idempotent,
				idempotent ? KeySetter(requestType, compilation) : null,
				declaration,
				requestType.ContainingAssembly?.Name ?? string.Empty);
		}

		private const string RequiresValidation = "System.ComponentModel.DataAnnotations.IRequiresValidation";
		private const string RequiresDataUnitOfWork = "System.Data.IRequiresDataUnitOfWork";
		private const string IdempotentRequest = "System.Handlers.IIdempotentRequest";

		/// <summary>
		/// How generated code returns the request with a key: "set" for a settable string <c>IdempotencyKey</c>, "with"
		/// for an init-only one on a record, null otherwise (a get-only key, a key of another type, or an accessor
		/// generated code cannot reach).
		/// </summary>
		/// <remarks>The first <c>IdempotencyKey</c> up the hierarchy decides, as C# member lookup does: the generated
		/// <c>request.IdempotencyKey = key</c> binds to it, a key that hides a base one included.</remarks>
		private static string? KeySetter(ITypeSymbol type, Compilation compilation)
		{
			for (ITypeSymbol? current = type; current is not null; current = current.BaseType)
			{
				foreach (ISymbol member in current.GetMembers("IdempotencyKey"))
				{
					if (member is not IPropertySymbol { IsStatic: false } property)
					{
						continue;
					}

					// An override declaring only the getter keeps the setter of the property it overrides.
					IMethodSymbol? setMethod = property.SetMethod;
					for (IPropertySymbol? overridden = property.OverriddenProperty;
						setMethod is null && overridden is not null;
						overridden = overridden.OverriddenProperty)
					{
						setMethod = overridden.SetMethod;
					}

					// A key of another type sits beside an explicit implementation of the interface's string key.
					if (property.Type.SpecialType != SpecialType.System_String
						|| setMethod is not { } setter
						|| !compilation.IsSymbolAccessibleWithin(setter, compilation.Assembly))
					{
						return null;
					}

					return !setter.IsInitOnly ? "set" : type.IsRecord ? "with" : null;
				}
			}

			return null;
		}

		/// <summary>Whether <paramref name="type"/> implements the interface <paramref name="metadataName"/>.</summary>
		private static bool Implements(ITypeSymbol type, string metadataName) =>
			type.AllInterfaces.Any(contract => Symbols.IsNamed(contract, metadataName));

		private static bool IsBuiltInBehavior(INamedTypeSymbol type) =>
			type.MetadataName is "ValidationBehavior`1" or "ValidationBehavior`2" or "StreamValidationBehavior`2"
				or "PagedValidationBehavior`2" or "DataUnitOfWorkBehavior`1" or "DataUnitOfWorkBehavior`2"
				or "IdempotencyBehavior`1" or "IdempotencyBehavior`2"
			&& IsHandlersNamespace(type.ContainingNamespace);

		private const string AspNetCoreRegistrations = "Microsoft.Extensions.DependencyInjection.AspNetCoreBehaviorServiceCollectionExtensions";

		/// <summary>
		/// Whether the compilation can close the AspNetCore.Net behaviors, and the marked public requests of the
		/// referenced libraries that reference Xpandables.Handlers but not Xpandables.AspNetCore.Net: their own generated
		/// registration cannot name the behaviors, so the application closes them — or, without AspNetCore.Net, reports
		/// those of the libraries that generate a registration (XHG005): they have handlers the application registers.
		/// A class library without AspNetCore.Net collects nothing.
		/// </summary>
		public static BuiltInAvailability Availability(Compilation compilation, CancellationToken cancellationToken)
		{
			bool application = compilation.Options.OutputKind != OutputKind.DynamicallyLinkedLibrary;
			bool aspNetCore = compilation.GetTypeByMetadataName(AspNetCoreRegistrations) is not null;

			if (!aspNetCore && !application)
			{
				return new BuiltInAvailability(false, default, application);
			}

			// ponytail: walks the types of those libraries on every compilation (cached downstream by equality); emit an
			// index from the library's own generator if this shows in IDE latency.
			ImmutableArray<RequestModel>.Builder imported = ImmutableArray.CreateBuilder<RequestModel>();
			foreach (IAssemblySymbol assembly in compilation.SourceModule.ReferencedAssemblySymbols)
			{
				cancellationToken.ThrowIfCancellationRequested();

				// Without AspNetCore.Net only the libraries with handlers to register matter: a contracts-only library
				// generates no registration, its requests are handled (and protected) elsewhere.
				if (Symbols.IsGloballyNamed(compilation, assembly)
					&& NeedsTheApplication(assembly)
					&& (aspNetCore || assembly.GetTypeByMetadataName(Emitter.MetadataName(assembly.Name)) is not null))
				{
					CollectMarkedRequests(assembly.GlobalNamespace, compilation, imported, cancellationToken);
				}
			}

			return new BuiltInAvailability(
				aspNetCore,
				new EquatableArray<RequestModel>(imported.ToImmutable()),
				application);
		}

		private static bool NeedsTheApplication(IAssemblySymbol assembly)
		{
			if (assembly.Name.StartsWith("Xpandables.", StringComparison.Ordinal)
				|| assembly.Name.StartsWith("System.", StringComparison.Ordinal)
				|| assembly.Name.StartsWith("Microsoft.", StringComparison.Ordinal))
			{
				return false;
			}

			bool handlers = false;
			foreach (IModuleSymbol module in assembly.Modules)
			{
				foreach (AssemblyIdentity reference in module.ReferencedAssemblies)
				{
					if (reference.Name == "Xpandables.AspNetCore.Net")
					{
						return false;
					}

					handlers |= reference.Name == "Xpandables.Handlers";
				}
			}

			return handlers;
		}

		private static void CollectMarkedRequests(
			INamespaceOrTypeSymbol container,
			Compilation compilation,
			ImmutableArray<RequestModel>.Builder requests,
			CancellationToken cancellationToken)
		{
			foreach (ISymbol member in container.GetMembers())
			{
				if (member is INamespaceSymbol ns)
				{
					CollectMarkedRequests(ns, compilation, requests, cancellationToken);
					continue;
				}

				if (member is not INamedTypeSymbol type)
				{
					continue;
				}

				if (type is { TypeKind: TypeKind.Class, IsAbstract: false, IsStatic: false, TypeParameters.Length: 0 }
					&& !Usage.IsExcludedFromRegistration(type)
					&& compilation.IsSymbolAccessibleWithin(type, compilation.Assembly)
					&& (Implements(type, RequiresValidation) || Implements(type, RequiresDataUnitOfWork)))
				{
					foreach ((RequestShape shape, ITypeSymbol? response) in ShapesOf(type))
					{
						if (response is null || compilation.IsSymbolAccessibleWithin(response, compilation.Assembly))
						{
							requests.Add(CreateRequest(type, shape, response, null, compilation));
						}
					}
				}

				if (type.TypeParameters.Length == 0)
				{
					CollectMarkedRequests(type, compilation, requests, cancellationToken);
				}
			}
		}

		private static TypeArgument Argument(ITypeSymbol type, Compilation compilation)
		{
			ImmutableArray<string>.Builder convertible = ImmutableArray.CreateBuilder<string>();
			convertible.Add(Format(type));

			for (INamedTypeSymbol? current = type.BaseType; current is not null; current = current.BaseType)
			{
				convertible.Add(Format(current));
			}

			foreach (INamedTypeSymbol contract in type.AllInterfaces)
			{
				convertible.Add(Format(contract));
			}

			bool constructible = type is INamedTypeSymbol named && RequiredMembers.SatisfiesNew(named);

			return new TypeArgument(
				Format(type),
				new EquatableArray<string>(convertible.ToImmutable()),
				type.IsReferenceType,
				type.IsValueType,
				constructible,
				Reachability.IsReachable(type, compilation) && !Usage.IsErrorObsolete(type),
				type.NullableAnnotation != NullableAnnotation.Annotated
					&& type.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T,
				type.IsUnmanagedType,
				Usage.SuppressedIds(type));
		}

		/// <summary>
		/// A generic behavior that forwards its own type parameters, in order, to the pipeline interface: the only
		/// shape the emitter can close per request.
		/// </summary>
		private static OpenBehaviorModel? TryOpenBehavior(
			INamedTypeSymbol type,
			INamedTypeSymbol contract,
			ServiceKind kind,
			RequestShape? shape,
			LocationInfo? location)
		{
			if (kind is ServiceKind.Handler or ServiceKind.ExceptionHandler
				|| contract.TypeArguments.Length != type.TypeParameters.Length)
			{
				return null;
			}

			for (int i = 0; i < type.TypeParameters.Length; i++)
			{
				if (!SymbolEqualityComparer.Default.Equals(contract.TypeArguments[i], type.TypeParameters[i]))
				{
					return null;
				}
			}

			// A constraint type is matched without its nullable annotation (the argument's supertypes carry none); a
			// non-annotated one, like notnull, rejects a nullable argument (CS8631 / CS8714 otherwise).
			ImmutableArray<TypeParameterModel> parameters = [.. type.TypeParameters.Select(parameter => new TypeParameterModel(
				parameter.HasReferenceTypeConstraint,
				parameter.HasValueTypeConstraint || parameter.HasUnmanagedTypeConstraint,
				parameter.HasConstructorConstraint,
				new EquatableArray<string>([.. parameter.ConstraintTypes.Select(constraint =>
					Format(constraint.WithNullableAnnotation(NullableAnnotation.NotAnnotated), type.TypeParameters))]),
				parameter.HasNotNullConstraint
					|| (parameter.HasReferenceTypeConstraint && parameter.ReferenceTypeConstraintNullableAnnotation == NullableAnnotation.NotAnnotated)
					|| parameter.ConstraintTypes.Any(static constraint => constraint.NullableAnnotation == NullableAnnotation.NotAnnotated),
				parameter.HasUnmanagedTypeConstraint))];

			string arguments = type.TypeParameters.Length == 1 ? "<{0}>" : "<{0}, {1}>";

			return new OpenBehaviorModel(
				kind,
				shape ?? RequestShape.Void,
				Head(type) + arguments,
				type.ToDisplayString(NameFormat),
				new EquatableArray<TypeParameterModel>(parameters),
				location,
				Usage.SuppressedIds(type));
		}

		private static bool IsAccessible(RequestModel request) =>
			request.Request.IsAccessible && request.Response is not { IsAccessible: false };

		private static bool IsHandlersNamespace(INamespaceSymbol? ns) =>
			ns is { Name: "Handlers", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } };

		private static string Format(ITypeSymbol type) => Format(type, []);

		/// <summary>
		/// The fully qualified name of <paramref name="type"/>, with each of <paramref name="parameters"/> replaced by its
		/// index (<c>{0}</c>, <c>{1}</c>): the same text for a constraint closed over a type argument and for that type's
		/// own interfaces, so the emitter compares constraints as strings.
		/// </summary>
		private static string Format(ITypeSymbol type, ImmutableArray<ITypeParameterSymbol> parameters)
		{
			if (type is ITypeParameterSymbol parameter)
			{
				int index = parameters.IndexOf(parameter, SymbolEqualityComparer.Default);
				return index >= 0 ? "{" + index + "}" : parameter.Name;
			}

			if (type is INamedTypeSymbol { IsGenericType: true } named && !named.IsUnboundGenericType
				&& named.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T)
			{
				string suffix = type.NullableAnnotation == NullableAnnotation.Annotated ? "?" : string.Empty;
				return Head(named, parameters) + "<" + string.Join(", ", named.TypeArguments.Select(argument => Format(argument, parameters))) + ">" + suffix;
			}

			return type.ToDisplayString(NameFormat);
		}

		private static string Head(INamedTypeSymbol type) => Head(type, []);

		private static string Head(INamedTypeSymbol type, ImmutableArray<ITypeParameterSymbol> parameters) =>
			type.ContainingType is { } container
				? Format(container, parameters) + "." + Identifiers.Member(type.Name)
				: type.ContainingNamespace is { IsGlobalNamespace: false } ns
					? ns.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + "." + Identifiers.Member(type.Name)
					: "global::" + Identifiers.Member(type.Name);
	}
}
