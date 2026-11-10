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
using System.Security.Cryptography;

namespace System;

/// <summary>
/// Provides methods for generating random strings using specified characters.
/// </summary>
/// <remarks>This class includes methods to generate random strings of a specified length, utilizing either
/// default or custom lookup characters. The generated strings can include a variety of characters, making them suitable
/// for use in scenarios such as password generation or unique identifiers.</remarks>
public static class TextGenerator
{
	/// <summary>
	/// The lookup characters used to generate random string: the 64 URL-safe ASCII characters (letters, digits, <c>-</c>
	/// and <c>_</c>), safe in URLs, headers and file names.
	/// </summary>
	public const string LookupCharacters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_";

	/// <summary>  
	/// Generates a random string of the specified length using the default   
	/// lookup characters.  
	/// </summary>  
	/// <param name="length">The length of the random string to generate.   
	/// Must be between 1 and ushort.MaxValue.</param>  
	/// <returns>A random string of the specified length.</returns>  
	public static string Generate(int length) => Generate(length, LookupCharacters);

	/// <summary>  
	/// Generates a random string of the specified length using the provided   
	/// lookup characters.  
	/// </summary>  
	/// <param name="length">The length of the random string to generate.   
	/// Must be between 1 and ushort.MaxValue.</param>  
	/// <param name="lookupCharacters">The characters to use for generating   
	/// the random string. Cannot be null or whitespace.</param>  
	/// <returns>A random string of the specified length.</returns>  
	/// <exception cref="ArgumentOutOfRangeException">Thrown when the length   
	/// is less than 1 or greater than ushort.MaxValue.</exception>  
	/// <exception cref="ArgumentException">Thrown when the lookupCharacters
	/// is null or whitespace.</exception>
	public static string Generate(int length, string lookupCharacters)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(length, 1);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(length, ushort.MaxValue);
		ArgumentException.ThrowIfNullOrWhiteSpace(lookupCharacters);

		return RandomNumberGenerator.GetString(lookupCharacters, length);
	}
}
