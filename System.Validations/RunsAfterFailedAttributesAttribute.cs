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
/// Marks a validator that runs even when the generated attribute validator of its type reported errors. By default, the
/// custom validators of a type run only once its DataAnnotations rules pass: a rule that reads a member the attributes
/// require never sees it missing, and a failed request is not answered with a cascade of follow-up errors.
/// </summary>
/// <remarks>The attribute is inherited. It is read at compile time, by the generated attribute validator of the type: the
/// validator must be one that <c>AddX{Assembly}Validators()</c> of the type's assembly registers. A validator of another
/// assembly, a generic validator closed by hand, or one excluded from registration is not recognized, and does not run
/// after failed attributes.</remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class RunsAfterFailedAttributesAttribute : Attribute;
