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
namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// Marks a validator that replaces the generated attribute validator of the type it validates: <c>AddX{Assembly}Validators()</c>
/// registers this validator and not the attribute one, so each rule is checked — and reported — once. The attributes stay
/// on the type for what else reads them (OpenAPI, model metadata); the validator checks what they declare itself.
/// </summary>
/// <remarks>
/// The attribute is inherited: a validator derived from a marked validator replaces the attribute validator too. A validator
/// that replaces several types (one <c>IValidator&lt;T&gt;</c> per type) replaces each of them. Declared in another project than
/// the validated type, it is registered with <c>AddXReplacingValidator</c>, which removes the attribute validator the project
/// of the type registers, whichever <c>AddX{Assembly}Validators()</c> is called first; register a marked validator excluded
/// from registration the same way. A generic validator with closed contracts, registered by hand, replaces the attribute
/// validator of each closed type.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class ReplacesAttributeValidationAttribute : Attribute;
