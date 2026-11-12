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

namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// Generates, for every type of an assembly that implements <c>IRequiresValidation</c> and declares DataAnnotations
/// rules (validation attributes on its public properties or on the type, or <c>IValidatableObject</c>), a validator
/// with the semantics of <c>Validator.TryValidateObject(…, validateAllProperties: true)</c> and no reflection, and
/// <c>AddX{Assembly}Validators()</c>, which registers the assembly's validator classes and those generated validators.
/// </summary>
/// <remarks>The attributes are rebuilt from the compilation (constructor arguments and named arguments) and checked
/// through <c>GeneratedValidation</c> (Xpandables.Validations). Nothing is generated without the contracts, nor in the
/// assembly that declares them.</remarks>
[Generator]
public sealed partial class ValidatorGenerator : IIncrementalGenerator
{
	/// <summary>The tracking name of the step that turns one type declaration into its model.</summary>
	internal const string TypesStep = "ValidatorTypes";

	private static readonly DiagnosticDescriptor NotRegistered = new(
		"XVA001",
		"Validator or validated type not accessible from generated code",
		"'{0}' is not registered: {1}",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor GenericNotRegistered = new(
		"XVA002",
		"Generic validator or validated type",
		"'{0}' is generic and is not registered; register its closed forms with services.AddXValidator<T, TValidator>()",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor UnbuildableAttribute = new(
		"XVA003",
		"Validation attribute cannot be rebuilt by generated code",
		"'{0}' on '{1}' cannot be rebuilt by the generated validator (inaccessible constructor or type, or an argument that cannot be written as C#); '{1}' is not validated by attributes",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor NoValidator = new(
		"XVA004",
		"Validated type without validator",
		"'{0}', declared in {1}, implements IRequiresValidation but has no validation rule and no validator in the application nor in the assemblies it references: each validation of this type throws InvalidOperationException. Add DataAnnotations attributes or a validator (an attribute on a positional record parameter applies to the parameter: use [property: …]), mark the type [ValidatorResolvedAtRuntime] when a custom IValidatorProvider supplies its validator, or suppress XVA004 when the validator is registered by hand in a form the generator cannot relate to the type (an open generic validator closed with AddXValidator, a validator of a base type or interface).",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<TypeModel> types = context.SyntaxProvider
			.CreateSyntaxProvider(
				static (node, _) => Pipeline.IsClassWithBaseList(node),
				static (syntax, cancellationToken) => Parser.Parse(syntax, cancellationToken))
			.WhereNotNull()
			.WithTrackingName(TypesStep);

		context.RegisterSourceOutput(types, static (sourceContext, type) => Emitter.EmitValidator(sourceContext, type));

		IncrementalValueProvider<CompilationModel> compilation = context.CompilationProvider
			.Select(static (compilation, cancellationToken) =>
			{
				bool executable = compilation.Options.OutputKind is OutputKind.ConsoleApplication or OutputKind.WindowsApplication;
				bool contracts = compilation.GetTypeByMetadataName(Parser.RequiresValidationName) is { } contract
					&& !SymbolEqualityComparer.Default.Equals(contract.ContainingAssembly, compilation.Assembly);

				// Only an application checks XVA004: it sees every project that may declare a validated type or its validator.
				(EquatableArray<string> validated, EquatableArray<ImportedTypeModel> unvalidated) = executable && contracts
					? Parser.Imported(compilation, cancellationToken)
					: (default, default);

				return new CompilationModel(
					Pipeline.AssemblyName(compilation),
					executable,
					contracts,
					GeneratedNames.Colliding(compilation, Emitter.MetadataName(Pipeline.AssemblyName(compilation)), cancellationToken),
					validated,
					unvalidated);
			});

		context.RegisterSourceOutput(
			types.Collect().Combine(compilation),
			static (sourceContext, input) => Emitter.EmitRegistration(sourceContext, input.Left, input.Right));
	}

}
