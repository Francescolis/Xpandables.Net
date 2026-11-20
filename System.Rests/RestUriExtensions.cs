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
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;

namespace System.Rests;

/// <summary>Builds request paths: placeholder substitution and query strings.</summary>
public static class RestUriExtensions
{
	/// <summary>Replaces each <c>{key}</c> placeholder of <paramref name="path"/> (ordinal, case-insensitive) with its
	/// percent-encoded value.</summary>
	/// <remarks>Values are percent-encoded: substituted raw, a value containing '/', '?' or '#' would rewrite the route
	/// rather than fill a segment of it. A value fills one segment: an empty one would join its neighbours, and "." or
	/// ".." (which percent-encoding leaves as they are) would be removed by URI normalization, sending the request to
	/// another resource.</remarks>
	/// <param name="path">The path holding the placeholders.</param>
	/// <param name="pathString">The values, by placeholder name.</param>
	/// <returns>The path with its placeholders replaced.</returns>
	/// <exception cref="ArgumentException">A value whose placeholder is in <paramref name="path"/> is null, empty, "."
	/// or "..".</exception>
	public static string AddPathString(this string path, IDictionary<string, string> pathString) =>
		AddPathString(path, pathString, requestName: null);

	/// <summary>As <see cref="AddPathString(string, IDictionary{string, string})"/>, naming
	/// <paramref name="requestName"/> in the exception.</summary>
	internal static string AddPathString(string path, IDictionary<string, string> pathString, string? requestName)
	{
		ArgumentNullException.ThrowIfNull(path);
		ArgumentNullException.ThrowIfNull(pathString);

		// A dictionary is enumerated without boxing its enumerator.
		if (pathString is Dictionary<string, string> values)
		{
			foreach (KeyValuePair<string, string> parameter in values)
			{
				path = ReplacePlaceholder(path, parameter.Key, parameter.Value, requestName, pathString);
			}
		}
		else
		{
			foreach (KeyValuePair<string, string> parameter in pathString)
			{
				path = ReplacePlaceholder(path, parameter.Key, parameter.Value, requestName, pathString);
			}
		}

		return path;
	}

	/// <summary>Replaces every <c>{key}</c> of <paramref name="path"/> with the encoded value, without building the
	/// placeholder; the path itself when it has none.</summary>
	/// <exception cref="ArgumentException">The placeholder is in the path and <paramref name="value"/> is null, empty,
	/// "." or "..".</exception>
	// pathString is the caller's argument, named by the exception; the values come from key and value.
	private static string ReplacePlaceholder(string path, string key, string? value, string? requestName, IDictionary<string, string> pathString)
	{
		int index = IndexOfPlaceholder(path, key, 0);
		if (index < 0)
		{
			return path;
		}

		if (string.IsNullOrEmpty(value) || value is "." or "..")
		{
			string what = value is null ? "null" : value.Length == 0 ? "empty" : $"'{value}'";
			string of = requestName is null ? string.Empty : $" of the request '{requestName}'";
			throw new ArgumentException(
				$"The path value '{key}'{of} is {what}: a path segment cannot be empty, '.' or '..'.",
				nameof(pathString));
		}

		string encoded = Uri.EscapeDataString(value);
		var result = new DefaultInterpolatedStringHandler(0, 0, CultureInfo.InvariantCulture, stackalloc char[256]);
		int copied = 0;
		while (index >= 0)
		{
			result.AppendFormatted(path.AsSpan(copied, index - copied));
			result.AppendFormatted(encoded);
			copied = index + key.Length + 2;
			index = IndexOfPlaceholder(path, key, copied);
		}

		result.AppendFormatted(path.AsSpan(copied));
		return result.ToStringAndClear();
	}

	private static int IndexOfPlaceholder(string path, string key, int from)
	{
		for (int index = path.IndexOf('{', from, StringComparison.Ordinal); index >= 0 && index + key.Length + 1 < path.Length; index = path.IndexOf('{', index + 1, StringComparison.Ordinal))
		{
			if (path[index + key.Length + 1] == '}'
				&& path.AsSpan(index + 1, key.Length).Equals(key, StringComparison.OrdinalIgnoreCase))
			{
				return index;
			}
		}

		return -1;
	}

	/// <summary>Appends <paramref name="queryString"/> to <paramref name="path"/>, before any fragment; null values are
	/// omitted (a bare "key=" would be a different thing on the wire: present but empty).</summary>
	/// <param name="path">The base path, which may already hold a query and a fragment.</param>
	/// <param name="queryString">The query parameters to append.</param>
	/// <returns>The path with the query string appended.</returns>
	public static string AddQueryString(this string path, IDictionary<string, string?>? queryString)
	{
		ArgumentNullException.ThrowIfNull(path);
		if (queryString is null)
		{
			return path;
		}

		int anchorIndex = path.IndexOf('#', StringComparison.Ordinal);
		string beforeAnchor = anchorIndex == -1 ? path : path[..anchorIndex];
		string anchor = anchorIndex == -1 ? string.Empty : path[anchorIndex..];
		bool hasQuery = beforeAnchor.Contains('?', StringComparison.Ordinal);

		StringBuilder builder = new(path.Length + (16 * queryString.Count));
		_ = builder.Append(beforeAnchor);
		foreach (KeyValuePair<string, string?> parameter in queryString)
		{
			if (parameter.Value is null)
			{
				continue;
			}

			_ = builder.Append(hasQuery ? '&' : '?')
				.Append(UrlEncoder.Default.Encode(parameter.Key))
				.Append('=')
				.Append(UrlEncoder.Default.Encode(parameter.Value));
			hasQuery = true;
		}

		return builder.Append(anchor).ToString();
	}
}
