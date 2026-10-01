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
using System.Text;
using System.Text.Encodings.Web;

namespace System.Rests;

/// <summary>Builds request paths: placeholder substitution and query strings.</summary>
public static class RestUriExtensions
{
	/// <summary>Replaces each <c>{key}</c> placeholder of <paramref name="path"/> (ordinal, case-insensitive) with its
	/// percent-encoded value.</summary>
	/// <remarks>Values are percent-encoded: substituting them raw let a value containing '/', '?', '#' or ".." rewrite
	/// the route rather than fill a segment of it.</remarks>
	/// <param name="path">The path holding the placeholders.</param>
	/// <param name="pathString">The values, by placeholder name.</param>
	/// <returns>The path with its placeholders replaced.</returns>
	public static string AddPathString(this string path, IDictionary<string, string> pathString)
	{
		ArgumentNullException.ThrowIfNull(path);
		ArgumentNullException.ThrowIfNull(pathString);

		foreach (KeyValuePair<string, string> parameter in pathString)
		{
			path = path.Replace(
				string.Concat("{", parameter.Key, "}"),
				Uri.EscapeDataString(parameter.Value ?? string.Empty),
				StringComparison.OrdinalIgnoreCase);
		}

		return path;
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
