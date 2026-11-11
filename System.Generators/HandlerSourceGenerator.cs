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
using System.Generators;

using Microsoft.CodeAnalysis;

namespace System.Handlers;

/// <summary>
/// Generates, for an assembly that declares request handlers or pipeline behaviors, one registration method
/// <c>System.Handlers.Generated.{Assembly}HandlerRegistrations.AddX{Assembly}Handlers(IServiceCollection)</c>
/// that registers them with closed types, so that the whole pipeline works under Native AOT.
/// </summary>
/// <remarks>
/// <para>Handlers, behaviors, pre- and post-behaviors and exception handlers of every request shape are registered
/// with their closed types. A generic behavior whose type parameters are those of its pipeline interface is registered
/// once per request of the assembly whose shape and type arguments satisfy its constraints. The built-in behaviors
/// are registered per request, by its markers: authorization for the requests implementing
/// <c>IAuthorizedRequest</c>, caching for the void and response requests implementing <c>ICacheableRequest</c>, and —
/// when the assembly references Xpandables.AspNetCore.Net — validation for the reference-type requests implementing
/// <c>IRequiresValidation</c>, unit of work for the void and response reference-type requests implementing
/// <c>IRequiresDataUnitOfWork</c>, and idempotency, with the <c>Idempotency-Key</c> setter of a settable key, for
/// those also implementing <c>IIdempotentRequest</c>, including the requests of the referenced libraries that do not
/// reference Xpandables.AspNetCore.Net themselves (the usual application layer). An application (not a class library)
/// without Xpandables.AspNetCore.Net that handles a request carrying one of these markers, or references such a
/// library with one, is an error (XHG005); a class library may, and the application that references the package
/// closes the behaviors of its requests.</para>
/// <para>The class and method names carry the assembly name, so two assemblies using the generator can be referenced
/// by one application.</para>
/// </remarks>
[Generator]
public sealed partial class HandlerSourceGenerator : IIncrementalGenerator
{
	/// <summary>The tracking name of the step that turns one type declaration into its model.</summary>
	internal const string TypesStep = "HandlerTypes";

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<TypeModel> types = context.SyntaxProvider
			.CreateSyntaxProvider(
				static (node, _) => Pipeline.IsClassWithBaseList(node),
				static (syntaxContext, cancellationToken) => Parser.Parse(syntaxContext, cancellationToken))
			.WhereNotNull()
			.WithTrackingName(TypesStep);

		IncrementalValueProvider<(string Name, EquatableArray<string> Colliding)> assemblyName = context.CompilationProvider
			.Select(static (compilation, cancellationToken) =>
			{
				string name = Pipeline.AssemblyName(compilation);
				return (name, GeneratedNames.Colliding(compilation, Emitter.MetadataName(name), cancellationToken));
			});

		// AspNetCore.Net's closed registrations of its validation, unit-of-work and idempotency behaviors, when the
		// compilation references it (the generated registration calls them), with the marked requests of the referenced
		// libraries that cannot call them themselves; an application without it reports those requests (XHG005).
		IncrementalValueProvider<BuiltInAvailability> availability = context.CompilationProvider
			.Select(static (compilation, cancellationToken) => Parser.Availability(compilation, cancellationToken));

		context.RegisterSourceOutput(
			types.Collect().Combine(assemblyName).Combine(availability),
			static (sourceContext, input) => Emitter.Emit(sourceContext, input.Left.Right.Name, input.Left.Right.Colliding, input.Left.Left, input.Right));
	}

}
