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
using System.Text;
using System.Text.Json;

namespace System.Collections;

/// <summary>
/// Provides extension methods for converting <see cref="ValidationResult"/> instances to <see
/// cref="ElementCollection"/> objects keyed by the JSON names of the members.
/// </summary>
/// <remarks>A member name becomes a key: a JSON path (<c>$.json_name</c>, which the generated attribute validator writes for
/// a property with <c>[JsonPropertyName]</c>) is kept as written after <c>$.</c>; <see cref="ObjectLevelKey"/> and any other
/// name starting with <c>$</c> are kept; any other name is a member path whose names go through the naming policy, its
/// <c>.</c> separators and <c>[i]</c> indexes kept (<c>Lines[0].Quantity</c> becomes <c>lines[0].quantity</c>).</remarks>
public static class ValidationResultExtensions
{
	/// <summary>
	/// Creates an <see cref="ElementCollection"/> containing entries for each member name associated with the
	/// current validation result error.
	/// </summary>
	/// <remarks>An error that names no member (an <see cref="IValidatableObject"/> rule across several
	/// properties, for instance) is kept under <see cref="ObjectLevelKey"/>, so no error message is lost.</remarks>
	/// <param name="validationResult">The validation result.</param>
	/// <param name="namingPolicy">The policy of the member names; <see langword="null"/> applies
	/// <see cref="JsonNamingPolicy.CamelCase"/>, the ASP.NET Core web default.</param>
	/// <returns>An <see cref="ElementCollection"/> containing one entry for each member name with the associated
	/// error message, or one entry under <see cref="ObjectLevelKey"/> when no member is named. Returns an empty
	/// collection if the error message is null.</returns>
	public static ElementCollection ToElementCollection(this ValidationResult validationResult, JsonNamingPolicy? namingPolicy = null)
	{
		ArgumentNullException.ThrowIfNull(validationResult);

		ElementEntry[] entries = [.. ToEntries(validationResult, namingPolicy ?? JsonNamingPolicy.CamelCase)];

		return entries.Length == 0
			? []
			: ElementCollection.With(entries);
	}

	/// <summary>
	/// Converts a sequence of <see cref="ValidationResult"/> instances to an <see cref="ElementCollection"/>.
	/// </summary>
	/// <remarks>Errors that name no member are kept under <see cref="ObjectLevelKey"/>.</remarks>
	/// <param name="source">The validation results.</param>
	/// <param name="namingPolicy">The policy of the member names; <see langword="null"/> applies
	/// <see cref="JsonNamingPolicy.CamelCase"/>, the ASP.NET Core web default.</param>
	/// <returns>An <see cref="ElementCollection"/> containing entries for all member names and error messages from the
	/// source validation results. Returns an empty collection if the source is empty or contains no
	/// valid entries.</returns>
	public static ElementCollection ToElementCollection(this IEnumerable<ValidationResult> source, JsonNamingPolicy? namingPolicy = null)
	{
		ArgumentNullException.ThrowIfNull(source);

		JsonNamingPolicy policy = namingPolicy ?? JsonNamingPolicy.CamelCase;
		ElementEntry[] entries = [.. source
				.Where(s => s is not null)
				.SelectMany(result => ToEntries(result, policy))];

		return entries.Length == 0
			? []
			: ElementCollection.With(entries);
	}

	/// <summary>
	/// The key under which an error that names no member is kept: <c>$</c>, the root of the validated object, as
	/// System.Text.Json and ASP.NET Core name it in their own errors.
	/// </summary>
	public const string ObjectLevelKey = "$";

	private static IEnumerable<ElementEntry> ToEntries(ValidationResult validationResult, JsonNamingPolicy namingPolicy)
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
				yield return new ElementEntry(Key(member, namingPolicy), message);
			}
		}

		if (!named)
		{
			yield return new ElementEntry(ObjectLevelKey, message);
		}
	}

	/// <summary>The key of <paramref name="member"/>: see the remarks of the class.</summary>
	private static string Key(string member, JsonNamingPolicy namingPolicy)
	{
		// "$." alone names no member: kept as written (an entry key cannot be empty).
		if (member.Length > 2 && member.StartsWith("$.", StringComparison.Ordinal))
		{
			return member[2..];
		}

		if (member.StartsWith('$', StringComparison.Ordinal))
		{
			return member;
		}

		if (member.AsSpan().IndexOfAny('.', '[') < 0)
		{
			return namingPolicy.ConvertName(member);
		}

		StringBuilder key = new(member.Length);
		int start = 0;
		for (int index = 0; index <= member.Length; index++)
		{
			if (index < member.Length && member[index] is not ('.' or '['))
			{
				continue;
			}

			if (index > start)
			{
				key.Append(namingPolicy.ConvertName(member[start..index]));
			}

			if (index == member.Length)
			{
				break;
			}

			if (member[index] == '[')
			{
				int close = member.IndexOf(']', index, StringComparison.Ordinal);
				if (close < 0)
				{
					// Not an index: the rest is kept as written.
					return key.Append(member, index, member.Length - index).ToString();
				}

				key.Append(member, index, close - index + 1);
				index = close;
			}
			else
			{
				key.Append('.');
			}

			start = index + 1;
		}

		return key.ToString();
	}
}
