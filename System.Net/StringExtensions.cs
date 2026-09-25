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
using System.Collections;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace System;

/// <summary>
/// Provides extension methods for working with string values.
/// </summary>
/// <remarks>This class contains methods that extend the functionality of the string type, enabling additional
/// operations such as deserialization or conversion. All methods are static and are intended to be used as extension
/// methods on string instances.</remarks>
public static partial class StringExtensions
{
	/// <summary>
	/// </summary>
	/// <param name="value">The string value.</param>
	extension(string value)
	{
		/// <summary>
		/// Deserializes the current JSON string value to an instance of the ElementCollection class.
		/// </summary>
		/// <returns>An ElementCollection representing the deserialized JSON value; a new empty collection when the JSON
		/// is <c>null</c>.</returns>
		/// <exception cref="JsonException">Thrown when the JSON is invalid or cannot be deserialized to an ElementCollection.</exception>
		/// <exception cref="NotSupportedException">Thrown when the type is not supported for deserialization.</exception>
		public ElementCollection ToElementCollection() =>
			JsonSerializer.Deserialize(value, ElementCollectionContext.Default.ElementCollection) ?? [];

		/// <summary>
		/// Splits the type name stored in the current instance into its constituent parts based on common naming
		/// conventions, such as transitions between lowercase and uppercase letters, acronyms, and digits.
		/// </summary>
		/// <remarks>This method is useful for formatting type names for display or analysis, especially
		/// when working with names that use PascalCase, camelCase, or include acronyms and digits.</remarks>
		/// <returns>A string containing the separated parts of the type name, joined by spaces.</returns>
		/// <exception cref="InvalidOperationException">Thrown if the regular expression used to split the type name fails to produce matches.</exception>
		public string SplitTypeName()
		{
			ArgumentNullException.ThrowIfNull(value);

			// Regex to split on transitions: lowercase?uppercase, acronym?normal, letter?digit, digit?letter
			MatchCollection parts = TypeNameFormaterRegex().Matches(value)
							 ?? throw new InvalidOperationException("Regex failed");

			return string.Join(" ", parts);
		}
	}

	[GeneratedRegex(@"([A-Z]+(?=$|[A-Z][a-z0-9])|[A-Z]?[a-z0-9]+)")]
	private static partial Regex TypeNameFormaterRegex();

}
