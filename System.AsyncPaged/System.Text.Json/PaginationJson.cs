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
using System.Text.Json.Serialization;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Text.Json;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// The <c>pagination</c> of a paged JSON body, a contract fixed for every client and server whatever their serializer
/// options: <c>totalCount</c> (a number or null), <c>pageSize</c>, <c>currentPage</c> (numbers) and
/// <c>continuationToken</c> (a string or null), all four always written. Reading matches the names in any casing, skips
/// other members, and reads a missing member as its default (a null total, a zero page size or page).
/// </summary>
internal static class PaginationJson
{
	private static readonly JsonEncodedText TotalCount = JsonEncodedText.Encode("totalCount");
	private static readonly JsonEncodedText PageSize = JsonEncodedText.Encode("pageSize");
	private static readonly JsonEncodedText CurrentPage = JsonEncodedText.Encode("currentPage");
	private static readonly JsonEncodedText ContinuationToken = JsonEncodedText.Encode("continuationToken");

	/// <summary>Writes <paramref name="pagination"/> as a JSON object.</summary>
	internal static void Write(Utf8JsonWriter writer, in Pagination pagination)
	{
		writer.WriteStartObject();

		if (pagination.TotalCount is { } totalCount)
		{
			writer.WriteNumber(TotalCount, totalCount);
		}
		else
		{
			writer.WriteNull(TotalCount);
		}

		writer.WriteNumber(PageSize, pagination.PageSize);
		writer.WriteNumber(CurrentPage, pagination.CurrentPage);

		if (pagination.ContinuationToken is { } continuationToken)
		{
			writer.WriteString(ContinuationToken, continuationToken);
		}
		else
		{
			writer.WriteNull(ContinuationToken);
		}

		writer.WriteEndObject();
	}

	/// <summary>Reads the pagination from <paramref name="json"/>, one complete JSON value; null is
	/// <see cref="Pagination.Empty"/>.</summary>
	/// <exception cref="JsonException">The value is not an object, or a member has the wrong type.</exception>
	/// <exception cref="ArgumentOutOfRangeException">A count is negative (<see cref="Pagination.Create"/>).</exception>
	internal static Pagination Read(ReadOnlySpan<byte> json)
	{
		var reader = new Utf8JsonReader(json, isFinalBlock: true, state: default);
		_ = reader.Read();

		if (reader.TokenType == JsonTokenType.Null)
		{
			return Pagination.Empty;
		}

		if (reader.TokenType != JsonTokenType.StartObject)
		{
			throw new JsonException($"The \"pagination\" of a paged JSON body must be an object; found a {reader.TokenType} value.");
		}

		int? totalCount = null;
		int pageSize = 0;
		int currentPage = 0;
		string? continuationToken = null;

		while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
		{
			Member member = Match(ref reader);
			_ = reader.Read();

			switch (member)
			{
				case Member.TotalCount:
					totalCount = reader.TokenType == JsonTokenType.Null ? null : ReadCount(ref reader, "totalCount");
					break;
				case Member.PageSize:
					pageSize = ReadCount(ref reader, "pageSize");
					break;
				case Member.CurrentPage:
					currentPage = ReadCount(ref reader, "currentPage");
					break;
				case Member.ContinuationToken:
					continuationToken = reader.TokenType switch
					{
						JsonTokenType.Null => null,
						JsonTokenType.String => reader.GetString(),
						_ => throw new JsonException(
							$"The pagination's \"continuationToken\" must be a string or null; found a {reader.TokenType} value.")
					};
					break;
				default:
					reader.Skip();
					break;
			}
		}

		return Pagination.Create(pageSize, currentPage, continuationToken, totalCount);
	}

	private static int ReadCount(ref Utf8JsonReader reader, string name) =>
		reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int value)
			? value
			: throw new JsonException(reader.TokenType == JsonTokenType.Number
				? $"The pagination's \"{name}\" must be a whole number that fits in 32 bits; found {Encoding.UTF8.GetString(reader.ValueSpan)}."
				: $"The pagination's \"{name}\" must be a whole number; found a {reader.TokenType} value.");

	/// <summary>The member the current property name stands for: the exact name first, then any casing.</summary>
	private static Member Match(ref Utf8JsonReader reader)
	{
		if (reader.ValueTextEquals("totalCount"u8))
		{
			return Member.TotalCount;
		}

		if (reader.ValueTextEquals("pageSize"u8))
		{
			return Member.PageSize;
		}

		if (reader.ValueTextEquals("currentPage"u8))
		{
			return Member.CurrentPage;
		}

		if (reader.ValueTextEquals("continuationToken"u8))
		{
			return Member.ContinuationToken;
		}

		string name = reader.GetString()!;
		return name.Equals("totalCount", StringComparison.OrdinalIgnoreCase) ? Member.TotalCount
			: name.Equals("pageSize", StringComparison.OrdinalIgnoreCase) ? Member.PageSize
			: name.Equals("currentPage", StringComparison.OrdinalIgnoreCase) ? Member.CurrentPage
			: name.Equals("continuationToken", StringComparison.OrdinalIgnoreCase) ? Member.ContinuationToken
			: Member.None;
	}

	private enum Member
	{
		None,
		TotalCount,
		PageSize,
		CurrentPage,
		ContinuationToken
	}
}
