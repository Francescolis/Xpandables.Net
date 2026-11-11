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

namespace System.Handlers;

public sealed partial class HandlerSourceGenerator
{
	/// <summary>The four request shapes of Xpandables.Handlers.</summary>
	private enum RequestShape
	{
		Void,
		Response,
		Stream,
		Paged,
	}

	/// <summary>The role a type plays for a request.</summary>
	private enum ServiceKind
	{
		Handler,
		PreBehavior,
		Behavior,
		PostBehavior,
		ExceptionHandler,
	}

	/// <summary>A type argument as the constraint check sees it: its name and what it can be converted to.</summary>
	private sealed record TypeArgument(
		string Name,
		EquatableArray<string> ConvertibleTo,
		bool IsReferenceType,
		bool IsValueType,
		bool HasParameterlessConstructor,
		bool IsAccessible,
		bool IsNonNullable,
		bool IsUnmanaged,
		EquatableArray<string> SuppressedIds);

	/// <summary>One shape of one request type.</summary>
	/// <param name="Shape">The shape.</param>
	/// <param name="Request">The request type.</param>
	/// <param name="Response">The response or item type; null for a void request.</param>
	/// <param name="IsAuthorized">Whether the request implements <c>IAuthorizedRequest</c>.</param>
	/// <param name="IsCacheable">Whether the request implements <c>ICacheableRequest</c>.</param>
	/// <param name="IsValidated">Whether the request implements <c>System.ComponentModel.DataAnnotations.IRequiresValidation</c>.</param>
	/// <param name="IsTransactional">Whether the request implements <c>System.Data.IRequiresDataUnitOfWork</c>.</param>
	/// <param name="IsIdempotent">Whether the request implements <c>System.Handlers.IIdempotentRequest</c>.</param>
	/// <param name="IdempotencyKeySetter">
	/// How generated code sets the key read from the <c>Idempotency-Key</c> header: "set", "with" (an init-only key
	/// of a record), or null when it cannot.
	/// </param>
	/// <param name="Declaration">Where the request is declared, when it is declared in this assembly.</param>
	/// <param name="Assembly">The name of the assembly that declares the request.</param>
	private sealed record RequestModel(
		RequestShape Shape,
		TypeArgument Request,
		TypeArgument? Response,
		bool IsAuthorized,
		bool IsCacheable,
		bool IsValidated,
		bool IsTransactional,
		bool IsIdempotent,
		string? IdempotencyKeySetter,
		LocationInfo? Declaration,
		string Assembly)
	{
		public string Key => $"{Request.Name}|{Shape}|{Response?.Name}";
	}

	/// <summary>The built-in behavior registrations the compilation can call.</summary>
	/// <param name="AspNetCore">Whether AspNetCore.Net's closed behavior registrations are referenced.</param>
	/// <param name="Imported">
	/// The marked requests of referenced libraries that do not reference AspNetCore.Net: closed by a compilation that
	/// references it, reported (XHG005) by an application that does not.
	/// </param>
	/// <param name="Application">
	/// Whether the compilation is an application (not a class library): only an application must reference
	/// Xpandables.AspNetCore.Net to handle a marked request (XHG005).
	/// </param>
	private sealed record BuiltInAvailability(bool AspNetCore, EquatableArray<RequestModel> Imported, bool Application);

	/// <summary>A closed service a concrete class provides for one request.</summary>
	/// <param name="Kind">The pipeline role.</param>
	/// <param name="Request">The request it serves.</param>
	/// <param name="Implementation">The closed implementation type.</param>
	/// <param name="Location">The declaration.</param>
	/// <param name="SuppressedIds">The ids a reference to the implementation raises (see <c>Usage.SuppressedIds</c>).</param>
	private sealed record ServiceModel(
		ServiceKind Kind,
		RequestModel Request,
		string Implementation,
		LocationInfo? Location,
		EquatableArray<string> SuppressedIds);

	/// <summary>The constraints of one type parameter of an open-generic behavior.</summary>
	/// <param name="ReferenceType">The <c>class</c> constraint.</param>
	/// <param name="ValueType">The <c>struct</c> constraint.</param>
	/// <param name="Constructor">The <c>new()</c> constraint.</param>
	/// <param name="Types">The type constraints, with <c>{0}</c> for the request and <c>{1}</c> for the response.</param>
	/// <param name="NotNull">The <c>notnull</c> constraint, a non-nullable <c>class</c> one, or a non-nullable type constraint.</param>
	/// <param name="Unmanaged">The <c>unmanaged</c> constraint.</param>
	private sealed record TypeParameterModel(
		bool ReferenceType,
		bool ValueType,
		bool Constructor,
		EquatableArray<string> Types,
		bool NotNull,
		bool Unmanaged);

	/// <summary>A generic behavior forwarding its type parameters to its pipeline interface.</summary>
	/// <param name="Kind">The pipeline role.</param>
	/// <param name="Shape">The request shape it serves; any shape for a pre-behavior.</param>
	/// <param name="Template">The closed type name, with <c>{0}</c> for the request and <c>{1}</c> for the response.</param>
	/// <param name="Name">The display name, for diagnostics.</param>
	/// <param name="Parameters">The constraints of each type parameter, request first.</param>
	/// <param name="Location">The declaration.</param>
	/// <param name="SuppressedIds">The ids a reference to the behavior raises (see <c>Usage.SuppressedIds</c>).</param>
	private sealed record OpenBehaviorModel(
		ServiceKind Kind,
		RequestShape Shape,
		string Template,
		string Name,
		EquatableArray<TypeParameterModel> Parameters,
		LocationInfo? Location,
		EquatableArray<string> SuppressedIds);

	/// <summary>What one type declaration contributes.</summary>
	/// <param name="Name">The fully qualified type name.</param>
	/// <param name="Requests">The request shapes the type declares, or uses as a closed service.</param>
	/// <param name="Services">The closed services the type provides.</param>
	/// <param name="OpenBehaviors">The open-generic behaviors the type is.</param>
	/// <param name="Inaccessible">Where the type is declared, when it provides services but generated code cannot reference it.</param>
	/// <param name="InaccessibleReason">Why generated code cannot reference it.</param>
	private sealed record TypeModel(
		string Name,
		EquatableArray<RequestModel> Requests,
		EquatableArray<ServiceModel> Services,
		EquatableArray<OpenBehaviorModel> OpenBehaviors,
		LocationInfo? Inaccessible,
		string? InaccessibleReason = null);
}
