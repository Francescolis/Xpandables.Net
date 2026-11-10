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

/// <summary>The steps of <see cref="Validator.TryValidateObject(object, ValidationContext, ICollection{ValidationResult}?, bool)"/>
/// that the generated attribute validators call, without reflection. Not meant to be called directly.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class GeneratedValidation
{
	/// <summary>A context built with the Native AOT safe constructor (the display name is known at compile time).</summary>
	public static ValidationContext CreateContext(object instance, string displayName, string? memberName, IServiceProvider? services) =>
		new(instance, displayName, services, items: null) { MemberName = memberName };

	/// <summary>Validates a value against its attributes: the first <see cref="RequiredAttribute"/> first and, when it
	/// fails, nothing else; then every other attribute.</summary>
	public static void Validate(object? value, ValidationContext context, ValidationAttribute[] attributes, ref ICollection<ValidationResult>? errors)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(attributes);

		RequiredAttribute? required = null;
		foreach (ValidationAttribute attribute in attributes)
		{
			if (attribute is RequiredAttribute found)
			{
				required = found;
				break;
			}
		}

		if (required?.GetValidationResult(value, context) is { } missing)
		{
			(errors ??= new List<ValidationResult>()).Add(Localized(missing, required, context));
			return;
		}

		foreach (ValidationAttribute attribute in attributes)
		{
			if (!ReferenceEquals(attribute, required) && attribute.GetValidationResult(value, context) is { } failure)
			{
				(errors ??= new List<ValidationResult>()).Add(Localized(failure, attribute, context));
			}
		}
	}

	/// <summary>Adds the failures of <see cref="IValidatableObject.Validate(ValidationContext)"/>.</summary>
	public static void ValidateObject(IValidatableObject instance, ValidationContext context, ref ICollection<ValidationResult>? errors)
	{
		ArgumentNullException.ThrowIfNull(instance);

		foreach (ValidationResult? result in instance.Validate(context) ?? [])
		{
			if (result != ValidationResult.Success)
			{
				(errors ??= new List<ValidationResult>()).Add(result!);
			}
		}
	}

	/// <summary>The results with each member name passed through <paramref name="memberName"/>: the generated validator of a
	/// type with <c>[JsonPropertyName]</c> properties names them by their JSON path (<c>$.json_name</c>).
	/// A result whose names are all unchanged is kept as is (a subclass stays intact); a renamed one is rebuilt as its
	/// message and member names.</summary>
	/// <param name="errors">The failures, or <see langword="null"/> when there are none.</param>
	/// <param name="memberName">The conversion of a member name.</param>
	/// <returns>The renamed results; empty when there are no failures.</returns>
	public static IReadOnlyCollection<ValidationResult> Rename(ICollection<ValidationResult>? errors, Func<string, string> memberName)
	{
		ArgumentNullException.ThrowIfNull(memberName);

		if (errors is null)
		{
			return [];
		}

		List<ValidationResult> renamed = new(errors.Count);
		foreach (ValidationResult error in errors)
		{
			string[] names = [.. error.MemberNames.Select(memberName)];
			renamed.Add(names.SequenceEqual(error.MemberNames) ? error : new ValidationResult(error.ErrorMessage, names));
		}

		return renamed;
	}

	// The provider's message for an attribute without its own; the provider is resolved on failure only.
	private static ValidationResult Localized(ValidationResult failure, ValidationAttribute attribute, ValidationContext context) =>
		attribute.ErrorMessage is null
		&& attribute.ErrorMessageResourceType is null
		&& context.GetService(typeof(IValidationMessageProvider)) is IValidationMessageProvider provider
		&& provider.GetMessage(attribute, context) is { } message
			? new ValidationResult(message, failure.MemberNames)
			: failure;
}
