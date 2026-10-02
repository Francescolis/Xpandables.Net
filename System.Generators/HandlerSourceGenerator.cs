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

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace System.Handlers;

/// <summary>
/// Generates, for an assembly that declares request handlers or pipeline behaviors, one registration method
/// <c>System.Handlers.Generated.{Assembly}HandlerRegistrations.AddX{Assembly}Handlers(IServiceCollection, HandlerBehaviors)</c>
/// that registers them with closed types, so that the whole pipeline works under Native AOT.
/// </summary>
/// <remarks>
/// <para>Handlers, behaviors, pre- and post-behaviors and exception handlers of every request shape are registered
/// with their closed types. A generic behavior whose type parameters are those of its pipeline interface is registered
/// once per request of the assembly whose shape and type arguments satisfy its constraints. The built-in behaviors
/// selected by <c>HandlerBehaviors</c> are registered per request: exception for every request, authorization for the
/// requests implementing <c>IAuthorizedRequest</c>, caching for the void and response requests implementing
/// <c>ICacheableRequest</c>, and — when the assembly references Xpandables.AspNetCore.Net — validation for the
/// reference-type requests implementing <c>IRequiresValidation</c> and unit of work for the void and response
/// reference-type requests implementing
/// <c>IRequiresDataUnitOfWork</c>, including those of the referenced libraries that do not reference
/// Xpandables.AspNetCore.Net themselves (the usual application layer).</para>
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
				static (node, _) => IsCandidate(node),
				static (syntaxContext, cancellationToken) => Parser.Parse(syntaxContext, cancellationToken))
			.Where(static model => model is not null)
			.Select(static (model, _) => model!)
			.WithTrackingName(TypesStep);

		IncrementalValueProvider<(string Name, EquatableArray<string> Colliding)> assemblyName = context.CompilationProvider
			.Select(static (compilation, cancellationToken) =>
			{
				string name = compilation.AssemblyName ?? "Assembly";
				return (name, GeneratedNames.Colliding(compilation, Emitter.MetadataName(name), cancellationToken));
			});

		// AspNetCore.Net's closed registrations of its Validation and DataUnitOfWork behaviors, when the compilation
		// references it (the HandlerBehaviors.Validation / DataUnitOfWork flags call them), with the marked requests of the
		// referenced libraries that cannot call them themselves.
		IncrementalValueProvider<BuiltInAvailability> availability = context.CompilationProvider
			.Select(static (compilation, cancellationToken) => Parser.Availability(compilation, cancellationToken));

		context.RegisterSourceOutput(
			types.Collect().Combine(assemblyName).Combine(availability),
			static (sourceContext, input) => Emitter.Emit(sourceContext, input.Left.Right.Name, input.Left.Right.Colliding, input.Left.Left, input.Right));
	}

	private static bool IsCandidate(SyntaxNode node) =>
		node switch
		{
			ClassDeclarationSyntax { BaseList: not null } => true,
			RecordDeclarationSyntax { BaseList: not null } record => !record.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword),
			_ => false,
		};
}
