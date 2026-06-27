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
#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.ComponentModel.DataAnnotations;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides extension methods for validation operations.
/// </summary>
public static class ValidationExtensions
{
	/// <summary>
	/// Converts a collection of validation results into a <see cref="ValidationException"/>.	
	/// </summary>
	/// <param name="validationResults">The collection of validation results to convert.</param>
	/// <returns>A <see cref="ValidationException"/> if there is a single validation result, or a <see
	/// cref="MultipleValidationException"/> if there are multiple validation results.</returns>
	/// <exception cref="InvalidOperationException">The collection is empty.</exception>
	public static ValidationException ToValidationException(this IEnumerable<ValidationResult> validationResults)
	{
		ArgumentNullException.ThrowIfNull(validationResults);

		var resultsList = validationResults.ToList();

		if (resultsList.Count == 0)
		{
			throw new InvalidOperationException("Cannot create a ValidationException from an empty collection of ValidationResult.");
		}

		if (resultsList.Count == 1)
		{
			return new ValidationException(resultsList[0], null, null);
		}

		return new MultipleValidationException(resultsList);
	}
}
