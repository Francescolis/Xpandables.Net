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
/// Marks a type implementing <see cref="IRequiresValidation"/> whose validator is supplied at run time by a custom
/// <see cref="IValidatorProvider"/>: the generator does not report it (<c>XVA004</c>) when no rule and no validator
/// validates it, in its own assembly or in the application.
/// </summary>
/// <remarks>
/// The attribute is not inherited: each type it applies to is marked. Validating the type without a validator still throws
/// <see cref="InvalidOperationException"/>; the attribute only states that the provider supplies one.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class ValidatorResolvedAtRuntimeAttribute : Attribute;
