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

namespace System.ComponentModel.DataAnnotations;

public sealed partial class ValidatorGenerator
{
	/// <summary>A <c>[Display]</c> attribute rebuilt by the generated code (its <c>GetName()</c> is the display name).</summary>
	/// <param name="Creation">The C# expression that builds the attribute.</param>
	private sealed record DisplayModel(string Creation);

	/// <summary>A property that carries validation attributes.</summary>
	/// <param name="Name">The property name.</param>
	/// <param name="Display">The property's display attribute, if any.</param>
	/// <param name="Attributes">The C# expressions that build the property's validation attributes.</param>
	private sealed record PropertyModel(string Name, DisplayModel? Display, EquatableArray<string> Attributes);

	/// <summary>A property named otherwise in JSON (<c>[JsonPropertyName]</c>).</summary>
	/// <param name="Property">The property name.</param>
	/// <param name="JsonName">Its JSON name.</param>
	private sealed record JsonNameModel(string Property, string JsonName);

	/// <summary>A type that gets a generated attribute validator.</summary>
	/// <param name="FullName">The fully qualified type name (<c>global::…</c>).</param>
	/// <param name="ClassName">The generated validator's class name.</param>
	/// <param name="TypeName">The type's simple name (the default display name of the type context).</param>
	/// <param name="Display">The type's display attribute, if any.</param>
	/// <param name="Properties">The properties with validation attributes, in validation order.</param>
	/// <param name="TypeAttributes">The C# expressions that build the type's validation attributes.</param>
	/// <param name="IsValidatableObject">Whether the type implements <c>IValidatableObject</c>.</param>
	/// <param name="IsAsyncValidatableObject">Whether the type implements <c>IAsyncValidatableObject</c> (.NET 11): the
	/// asynchronous path calls its <c>ValidateAsync</c> instead of <c>Validate</c>.</param>
	/// <param name="HasAsyncAttributes">Whether a property or the type has an <c>AsyncValidationAttribute</c> (.NET 11).</param>
	/// <param name="SuppressedIds">The ids a reference to the type raises (see <c>Usage.SuppressedIds</c>).</param>
	/// <param name="JsonNames">The properties named otherwise in JSON: their members are renamed to <c>$.json_name</c>.</param>
	private sealed record ValidatedTypeModel(
		string FullName,
		string ClassName,
		string TypeName,
		DisplayModel? Display,
		EquatableArray<PropertyModel> Properties,
		EquatableArray<string> TypeAttributes,
		bool IsValidatableObject,
		bool IsAsyncValidatableObject,
		bool HasAsyncAttributes,
		EquatableArray<string> SuppressedIds,
		EquatableArray<JsonNameModel> JsonNames);

	/// <summary>A validator class, for one validated type it implements <c>IValidator&lt;T&gt;</c> for.</summary>
	/// <param name="Argument">The validated type (<c>global::…</c>).</param>
	/// <param name="Implementation">The validator class (<c>global::…</c>).</param>
	/// <param name="SuppressedIds">The ids references to both raise (see <c>Usage.SuppressedIds</c>).</param>
	/// <param name="ReplacesAttributes">Whether the validator is marked <c>[ReplacesAttributeValidation]</c>.</param>
	/// <param name="Registered">Whether <c>AddX{Assembly}Validators()</c> registers the validator (false for one excluded from registration, which only tells that the type is validated).</param>
	/// <param name="RunsAfterFailedAttributes">Whether the validator is marked <c>[RunsAfterFailedAttributes]</c>.</param>
	private sealed record ValidatorClassModel(string Argument, string Implementation, EquatableArray<string> SuppressedIds, bool ReplacesAttributes, bool Registered, bool RunsAfterFailedAttributes);

	/// <summary>A validated type with no rule at all: reported (XVA004) by the application unless a validator of the
	/// application or of a referenced assembly validates it.</summary>
	/// <param name="FullName">The fully qualified type name (<c>global::…</c>).</param>
	/// <param name="Diagnostic">The XVA004 diagnostic.</param>
	private sealed record UnvalidatedModel(string FullName, DiagnosticInfo Diagnostic);

	/// <summary>The XVA003 diagnostics of a type whose rules cannot all be rebuilt: reported by the registration step unless a validator replaces the attribute validator.</summary>
	/// <param name="FullName">The fully qualified type name (<c>global::…</c>).</param>
	/// <param name="Diagnostics">The XVA003 diagnostics.</param>
	private sealed record UnbuildableModel(string FullName, EquatableArray<DiagnosticInfo> Diagnostics);

	/// <summary>One declaration: the validated type it is (when it has rules), the validator classes it is, its diagnostics.</summary>
	/// <param name="Validated">The validated type, when it has rules the generated code can rebuild.</param>
	/// <param name="Validators">The validator classes, one per validated type.</param>
	/// <param name="Diagnostics">The diagnostics reported with the declaration.</param>
	/// <param name="Unvalidated">The type, when it has no rule at all (XVA004).</param>
	/// <param name="Unbuildable">The type, when a rule cannot be rebuilt (XVA003).</param>
	private sealed record TypeModel(
		ValidatedTypeModel? Validated,
		EquatableArray<ValidatorClassModel> Validators,
		EquatableArray<DiagnosticInfo> Diagnostics,
		UnvalidatedModel? Unvalidated,
		UnbuildableModel? Unbuildable);

	/// <summary>What the registration needs from the compilation.</summary>
	/// <param name="AssemblyName">The assembly name.</param>
	/// <param name="IsExecutable">Whether the compilation is an application (the method is emitted, empty if need be).</param>
	/// <param name="HasContracts">Whether Xpandables.Validations is referenced (and is not the compilation itself).</param>
	/// <param name="Colliding">The referenced assemblies that declare the same registration type.</param>
	/// <param name="ValidatedElsewhere">In an application, the types a validator of a referenced assembly validates (<c>global::…</c>).</param>
	/// <param name="UnvalidatedElsewhere">In an application, the types of referenced assemblies with no rule and no validator in their assembly.</param>
	/// <param name="ForcedCheck">The value of the <c>XpandablesValidationCheck</c> MSBuild property, when set.</param>
	/// <param name="ReferencesEndpointValidation">Whether the compilation references Xpandables.AspNetCore.Net, whose endpoint filters validate requests.</param>
	private sealed record CompilationModel(
		string AssemblyName,
		bool IsExecutable,
		bool HasContracts,
		EquatableArray<string> Colliding,
		EquatableArray<string> ValidatedElsewhere,
		EquatableArray<ImportedTypeModel> UnvalidatedElsewhere,
		bool? ForcedCheck,
		bool ReferencesEndpointValidation);

	/// <summary>A type of a referenced assembly with no rule and no validator in its assembly, read from that assembly's index.</summary>
	/// <param name="FullName">The fully qualified type name (<c>global::…</c>).</param>
	/// <param name="Assembly">The assembly that declares it.</param>
	private sealed record ImportedTypeModel(string FullName, string Assembly);
}
