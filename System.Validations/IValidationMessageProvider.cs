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
/// Provides the messages of the generated attribute validators: register one
/// (<c>services.AddSingleton&lt;IValidationMessageProvider, MyMessages&gt;()</c>) to localize the framework's messages,
/// which .NET ships in English only.
/// </summary>
/// <remarks>It is asked for each failed attribute that has no message of its own
/// (<see cref="ValidationAttribute.ErrorMessage"/> and <see cref="ValidationAttribute.ErrorMessageResourceType"/> both
/// <see langword="null"/>); an attribute with its own message keeps it; a custom attribute without them is asked too,
/// even if it overrides <c>FormatErrorMessage</c> (return <see langword="null"/> to keep its own text). It is resolved
/// from the <see cref="ValidationContext"/>'s services, the request's scope, on failure only.
/// An exception thrown by the provider propagates to the caller. Hand-written validators write their own messages.
/// <para>A provider that holds templates rather than finished messages lets the attribute fill its own placeholders with
/// <see cref="ValidationAttribute.FormatMessage(string, string)"/> (.NET 11), so it needs no per-attribute formatting:</para>
/// <code>
/// public string? GetMessage(ValidationAttribute attribute, ValidationContext context) =>
///     _templates.TryGetValue(attribute.GetType(), out string? template)
///         ? attribute.FormatMessage(template, context.DisplayName) // "{0} doit être entre {1} et {2}." for [Range]
///         : null;
/// </code></remarks>
public interface IValidationMessageProvider
{
	/// <summary>Gets the message of a failed attribute.</summary>
	/// <param name="attribute">The attribute that failed (its arguments: <see cref="RangeAttribute.Minimum"/>, …).</param>
	/// <param name="context">The context of the validation (<see cref="ValidationContext.DisplayName"/>, <see cref="ValidationContext.MemberName"/>).</param>
	/// <returns>The message, or <see langword="null"/> to keep the attribute's.</returns>
	string? GetMessage(ValidationAttribute attribute, ValidationContext context);
}
