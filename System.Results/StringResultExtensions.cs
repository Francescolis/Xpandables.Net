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
using System.Net;
using System.Text.Json;

namespace System.Results;

/// <summary>
/// Provides extension methods for converting string messages into <see cref="FailureResult"/> instances.
/// </summary>
public static class StringResultExtensions
{
	/// <summary>
	/// Extracts the <c>errors</c> section from a problem-details JSON payload embedded in a message.
	/// </summary>
	/// <param name="message">The message that may contain a problem-details JSON payload.</param>
	/// <returns>The extracted <see cref="ElementCollection"/> or <see cref="ElementCollection.Empty"/> when unavailable.</returns>
	public static ElementCollection ToErrors(this string message)
	{
		ArgumentNullException.ThrowIfNull(message);

		return TryParseProblemDetails(
			message,
			out _,
			out _,
			out _,
			out ElementCollection errors)
			? errors
			: ElementCollection.Empty;
	}

	/// <summary>
	/// Creates a <see cref="FailureResult"/> from a plain message or an embedded problem-details JSON payload.
	/// </summary>
	/// <param name="message">The message to convert into a failure result.</param>
	/// <returns>A <see cref="FailureResult"/> containing the parsed status, title, detail, and errors when available.</returns>
	public static FailureResult ToResult(this string message)
	{
		ArgumentNullException.ThrowIfNull(message);

		if (!TryParseProblemDetails(
			message,
			out HttpStatusCode statusCode,
			out string title,
			out string detail,
			out ElementCollection errors))
		{
			return CreateDefaultFailure(message);
		}

		return ExecutionResult
			.Failure(statusCode)
			.WithTitle(title)
			.WithDetail(detail)
			.WithErrors(errors);
	}

	private static bool TryParseProblemDetails(
		string message,
		out HttpStatusCode statusCode,
		out string title,
		out string detail,
		out ElementCollection errors)
	{
		statusCode = HttpStatusCode.BadRequest;
		title = string.Empty;
		detail = string.Empty;
		errors = ElementCollection.Empty;

		if (!TryGetJsonPayload(message, out string jsonPayload))
		{
			return false;
		}

#pragma warning disable CA1031 // Do not catch general exception types
		try
		{
			using var document = JsonDocument.Parse(jsonPayload);
			JsonElement root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object)
			{
				return false;
			}

			statusCode = TryGetStatusCode(root, out HttpStatusCode parsedStatusCode)
				? parsedStatusCode
				: TryExtractStatusCodeFromPrefix(message, out HttpStatusCode prefixStatusCode)
					? prefixStatusCode
					: HttpStatusCode.BadRequest;
			title = TryGetStringPropertyIgnoreCase(root, "title", out string? parsedTitle) && !string.IsNullOrWhiteSpace(parsedTitle)
				? parsedTitle
				: statusCode.Title;
			detail = TryGetStringPropertyIgnoreCase(root, "detail", out string? parsedDetail) && !string.IsNullOrWhiteSpace(parsedDetail)
				? parsedDetail
				: statusCode.Detail;
			errors = GetErrors(root);
			return true;
		}
		catch
		{
			return false;
		}
#pragma warning restore CA1031 // Do not catch general exception types
	}

	private static FailureResult CreateDefaultFailure(string message) =>
		ExecutionResult
			.Failure()
			.WithTitle(message)
			.WithDetail(HttpStatusCode.BadRequest.Detail);

	private static bool TryGetJsonPayload(string message, out string payload)
	{
		ReadOnlySpan<char> trimmed = message.AsSpan().Trim();
		if (trimmed.Length == 0)
		{
			payload = string.Empty;
			return false;
		}

		char first = trimmed[0];
		if (first is '{' or '[')
		{
			payload = trimmed.ToString();
			return true;
		}

		for (int i = 0; i < message.Length; i++)
		{
			char current = message[i];
			if (current is not '{' and not '[')
			{
				continue;
			}

			if (TryExtractBalancedJsonSegment(message, i, out payload))
			{
				return true;
			}
		}

		payload = string.Empty;
		return false;
	}

	private static bool TryExtractBalancedJsonSegment(string message, int startIndex, out string payload)
	{
		payload = string.Empty;
		if (startIndex < 0 || startIndex >= message.Length)
		{
			return false;
		}

		var delimiters = new Stack<char>();
		bool inString = false;
		bool isEscaped = false;

		for (int i = startIndex; i < message.Length; i++)
		{
			char current = message[i];

			if (inString)
			{
				if (isEscaped)
				{
					isEscaped = false;
					continue;
				}

				if (current == '\\')
				{
					isEscaped = true;
					continue;
				}

				if (current == '"')
				{
					inString = false;
				}

				continue;
			}

			if (current == '"')
			{
				inString = true;
				continue;
			}

			if (current is '{' or '[')
			{
				delimiters.Push(current);
				continue;
			}

			if (current is '}' or ']')
			{
				if (delimiters.Count == 0)
				{
					return false;
				}

				char opening = delimiters.Pop();
				if ((current == '}' && opening != '{') || (current == ']' && opening != '['))
				{
					return false;
				}

				if (delimiters.Count == 0)
				{
					payload = message[startIndex..(i + 1)];
					return true;
				}
			}
		}

		return false;
	}

	private static bool TryGetStatusCode(JsonElement root, out HttpStatusCode statusCode)
	{
		statusCode = HttpStatusCode.BadRequest;
		if (!TryGetPropertyIgnoreCase(root, "status", out JsonElement statusElement))
		{
			return false;
		}

		if (statusElement.ValueKind == JsonValueKind.Number && statusElement.TryGetInt32(out int statusValue)
			&& Enum.IsDefined(typeof(HttpStatusCode), statusValue))
		{
			statusCode = (HttpStatusCode)statusValue;
			return true;
		}

		return false;
	}

	private static bool TryGetStringPropertyIgnoreCase(JsonElement root, string name, out string? value)
	{
		value = null;
		if (!TryGetPropertyIgnoreCase(root, name, out JsonElement element) || element.ValueKind != JsonValueKind.String)
		{
			return false;
		}

		value = element.GetString();
		return true;
	}

	private static ElementCollection GetErrors(JsonElement root)
	{
		if (!TryGetPropertyIgnoreCase(root, "errors", out JsonElement errorsElement) || errorsElement.ValueKind != JsonValueKind.Object)
		{
			return ElementCollection.Empty;
		}

		var entries = new List<ElementEntry>();
		foreach (JsonProperty property in errorsElement.EnumerateObject())
		{
			if (string.IsNullOrWhiteSpace(property.Name))
			{
				continue;
			}

			if (property.Value.ValueKind == JsonValueKind.String)
			{
				string? value = property.Value.GetString();
				if (!string.IsNullOrWhiteSpace(value))
				{
					entries.Add(new ElementEntry(property.Name, value));
				}
				continue;
			}

			if (property.Value.ValueKind != JsonValueKind.Array)
			{
				continue;
			}

			List<string>? values = null;
			foreach (JsonElement item in property.Value.EnumerateArray())
			{
				if (item.ValueKind != JsonValueKind.String)
				{
					continue;
				}

				string? itemValue = item.GetString();
				if (string.IsNullOrWhiteSpace(itemValue))
				{
					continue;
				}

				values ??= [];
				values.Add(itemValue);
			}

			if (values is { Count: > 0 })
			{
				entries.Add(new ElementEntry(property.Name, values.ToArray()));
			}
		}

		return entries.Count == 0 ? ElementCollection.Empty : ElementCollection.With(entries);
	}

	private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
	{
		if (obj.TryGetProperty(name, out value))
		{
			return true;
		}

		foreach (JsonProperty property in obj.EnumerateObject())
		{
			if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
			{
				value = property.Value;
				return true;
			}
		}

		value = default;
		return false;
	}

	private static bool TryExtractStatusCodeFromPrefix(string message, out HttpStatusCode statusCode)
	{
		statusCode = HttpStatusCode.BadRequest;

		// Pattern: "Response status code does not indicate success: 409 (Conflict)."
		ReadOnlySpan<char> span = message.AsSpan();
		int colonIndex = span.IndexOf(':');
		if (colonIndex < 0)
		{
			return false;
		}

		ReadOnlySpan<char> afterColon = span[(colonIndex + 1)..].TrimStart();
		int spaceIndex = afterColon.IndexOf(' ');
		if (spaceIndex < 0)
		{
			return false;
		}

		ReadOnlySpan<char> statusCodeSpan = afterColon[..spaceIndex];
		if (int.TryParse(statusCodeSpan, out int statusValue) && Enum.IsDefined(typeof(HttpStatusCode), statusValue))
		{
			statusCode = (HttpStatusCode)statusValue;
			return true;
		}

		return false;
	}
}
