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
using System.ComponentModel.DataAnnotations;

namespace System.Collections;

/// <summary>
/// Provides extension methods for converting <see cref="ValidationResult"/> instances to <see
/// cref="ElementCollection"/> objects.
/// </summary>
public static class ValidationResultExtensions
{
	/// <summary>
	/// Creates an <see cref="ElementCollection"/> containing entries for each member name associated with the
	/// current validation result error.
	/// </summary>
	/// <remarks>An error that names no member (an <see cref="IValidatableObject"/> rule across several
	/// properties, for instance) is kept under <see cref="ObjectLevelKey"/>; it used to be dropped.</remarks>
	/// <returns>An <see cref="ElementCollection"/> containing one entry for each member name with the associated
	/// error message, or one entry under <see cref="ObjectLevelKey"/> when no member is named. Returns
	/// <see cref="ElementCollection.Empty"/> if the error message is null.</returns>
	public static ElementCollection ToElementCollection(this ValidationResult validationResult)
	{
		ArgumentNullException.ThrowIfNull(validationResult);

		ElementEntry[] entries = [.. ToEntries(validationResult)];

		return entries.Length == 0
			? ElementCollection.Empty
			: ElementCollection.With(entries);
	}

	/// <summary>
	/// Converts a sequence of <see cref="ValidationResult"/> instances to an <see cref="ElementCollection"/>.
	/// </summary>
	/// <remarks>Errors that name no member are kept under <see cref="ObjectLevelKey"/>.</remarks>
	/// <returns>An <see cref="ElementCollection"/> containing entries for all member names and error messages from the
	/// source validation results. Returns <see cref="ElementCollection.Empty"/> if the source is empty or contains no
	/// valid entries.</returns>
	public static ElementCollection ToElementCollection(this IEnumerable<ValidationResult> source)
	{
		ArgumentNullException.ThrowIfNull(source);

		ElementEntry[] entries = [.. source
				.Where(s => s is not null)
				.SelectMany(ToEntries)];

		return entries.Length == 0
			? ElementCollection.Empty
			: ElementCollection.With(entries);
	}

	/// <summary>
	/// The key under which an error that names no member is kept: <c>$</c>, the root of the validated object, as
	/// System.Text.Json and ASP.NET Core name it in their own errors.
	/// </summary>
	public const string ObjectLevelKey = "$";

	private static IEnumerable<ElementEntry> ToEntries(ValidationResult validationResult)
	{
		if (validationResult.ErrorMessage is not { } message)
		{
			yield break;
		}

		bool named = false;
		foreach (string member in validationResult.MemberNames ?? [])
		{
			if (!string.IsNullOrWhiteSpace(member))
			{
				named = true;
				yield return new ElementEntry(member, message);
			}
		}

		if (!named)
		{
			yield return new ElementEntry(ObjectLevelKey, message);
		}
	}
}
