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
using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json.Serialization;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Text.Json;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// The <c>pagination</c> of a paged JSON body: <c>totalCount</c>, <c>pageSize</c>, <c>currentPage</c> and
/// <c>continuationToken</c>, written and read without metadata.
/// </summary>
/// <remarks>The names follow the <see cref="JsonSerializerOptions.PropertyNamingPolicy"/> of the items' options, camelCase
/// without one, and are encoded with their <see cref="JsonSerializerOptions.Encoder"/>; members are left out as their
/// <see cref="JsonSerializerOptions.DefaultIgnoreCondition"/> says. Reading matches the names case-insensitively, skips
/// other members, and reads a missing member as its default (a null total, a zero page size or page).</remarks>
internal static class PaginationJson
{
	private static readonly Names s_camelCase = new(JsonNamingPolicy.CamelCase, encoder: null);
	private static readonly ConditionalWeakTable<JsonSerializerOptions, Names> s_names = [];

	/// <summary>Writes <paramref name="pagination"/> as a JSON object.</summary>
	internal static void Write(Utf8JsonWriter writer, in Pagination pagination, JsonSerializerOptions options)
	{
		Names names = NamesOf(options);
		JsonIgnoreCondition ignore = options.DefaultIgnoreCondition;
		bool writeNulls = ignore is not (JsonIgnoreCondition.WhenWritingNull or JsonIgnoreCondition.WhenWritingDefault);
		bool writeZeros = ignore != JsonIgnoreCondition.WhenWritingDefault;

		writer.WriteStartObject();

		if (pagination.TotalCount is { } totalCount)
		{
			writer.WriteNumber(names.TotalCount, totalCount);
		}
		else if (writeNulls)
		{
			writer.WriteNull(names.TotalCount);
		}

		if (writeZeros || pagination.PageSize != 0)
		{
			writer.WriteNumber(names.PageSize, pagination.PageSize);
		}

		if (writeZeros || pagination.CurrentPage != 0)
		{
			writer.WriteNumber(names.CurrentPage, pagination.CurrentPage);
		}

		if (pagination.ContinuationToken is { } continuationToken)
		{
			writer.WriteString(names.ContinuationToken, continuationToken);
		}
		else if (writeNulls)
		{
			writer.WriteNull(names.ContinuationToken);
		}

		writer.WriteEndObject();
	}

	/// <summary>Reads the pagination from <paramref name="json"/>, one complete JSON value; null is
	/// <see cref="Pagination.Empty"/>.</summary>
	/// <exception cref="JsonException">The value is not an object, or a member has the wrong type.</exception>
	/// <exception cref="ArgumentOutOfRangeException">A count is negative (<see cref="Pagination.Create"/>).</exception>
	internal static Pagination Read(ReadOnlySpan<byte> json, JsonSerializerOptions options)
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

		Names names = NamesOf(options);
		int? totalCount = null;
		int pageSize = 0;
		int currentPage = 0;
		string? continuationToken = null;

		while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
		{
			Member member = names.Match(ref reader);
			_ = reader.Read();

			switch (member)
			{
				case Member.TotalCount:
					totalCount = reader.TokenType == JsonTokenType.Null ? null : ReadCount(ref reader, names.TotalCountName);
					break;
				case Member.PageSize:
					pageSize = ReadCount(ref reader, names.PageSizeName);
					break;
				case Member.CurrentPage:
					currentPage = ReadCount(ref reader, names.CurrentPageName);
					break;
				case Member.ContinuationToken:
					continuationToken = reader.TokenType switch
					{
						JsonTokenType.Null => null,
						JsonTokenType.String => reader.GetString(),
						_ => throw new JsonException(
							$"The pagination's \"{names.ContinuationTokenName}\" must be a string or null; found a {reader.TokenType} value.")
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

	private static Names NamesOf(JsonSerializerOptions options) =>
		options.Encoder is null && (options.PropertyNamingPolicy is null || options.PropertyNamingPolicy == JsonNamingPolicy.CamelCase)
			? s_camelCase
			: s_names.GetValue(options, static options => new Names(options.PropertyNamingPolicy ?? JsonNamingPolicy.CamelCase, options.Encoder));

	private enum Member
	{
		None,
		TotalCount,
		PageSize,
		CurrentPage,
		ContinuationToken
	}

	private sealed class Names
	{
		internal Names(JsonNamingPolicy policy, JavaScriptEncoder? encoder)
		{
			TotalCountName = policy.ConvertName(nameof(Pagination.TotalCount));
			PageSizeName = policy.ConvertName(nameof(Pagination.PageSize));
			CurrentPageName = policy.ConvertName(nameof(Pagination.CurrentPage));
			ContinuationTokenName = policy.ConvertName(nameof(Pagination.ContinuationToken));

			TotalCount = JsonEncodedText.Encode(TotalCountName, encoder);
			PageSize = JsonEncodedText.Encode(PageSizeName, encoder);
			CurrentPage = JsonEncodedText.Encode(CurrentPageName, encoder);
			ContinuationToken = JsonEncodedText.Encode(ContinuationTokenName, encoder);

			_totalCountUtf8 = Encoding.UTF8.GetBytes(TotalCountName);
			_pageSizeUtf8 = Encoding.UTF8.GetBytes(PageSizeName);
			_currentPageUtf8 = Encoding.UTF8.GetBytes(CurrentPageName);
			_continuationTokenUtf8 = Encoding.UTF8.GetBytes(ContinuationTokenName);
		}

		private readonly byte[] _totalCountUtf8;
		private readonly byte[] _pageSizeUtf8;
		private readonly byte[] _currentPageUtf8;
		private readonly byte[] _continuationTokenUtf8;

		internal string TotalCountName { get; }
		internal string PageSizeName { get; }
		internal string CurrentPageName { get; }
		internal string ContinuationTokenName { get; }

		internal JsonEncodedText TotalCount { get; }
		internal JsonEncodedText PageSize { get; }
		internal JsonEncodedText CurrentPage { get; }
		internal JsonEncodedText ContinuationToken { get; }

		/// <summary>The member the current property name stands for: the exact name first, then any casing.</summary>
		internal Member Match(ref Utf8JsonReader reader)
		{
			if (reader.ValueTextEquals(_totalCountUtf8))
			{
				return Member.TotalCount;
			}

			if (reader.ValueTextEquals(_pageSizeUtf8))
			{
				return Member.PageSize;
			}

			if (reader.ValueTextEquals(_currentPageUtf8))
			{
				return Member.CurrentPage;
			}

			if (reader.ValueTextEquals(_continuationTokenUtf8))
			{
				return Member.ContinuationToken;
			}

			string name = reader.GetString()!;
			return name.Equals(TotalCountName, StringComparison.OrdinalIgnoreCase) ? Member.TotalCount
				: name.Equals(PageSizeName, StringComparison.OrdinalIgnoreCase) ? Member.PageSize
				: name.Equals(CurrentPageName, StringComparison.OrdinalIgnoreCase) ? Member.CurrentPage
				: name.Equals(ContinuationTokenName, StringComparison.OrdinalIgnoreCase) ? Member.ContinuationToken
				: Member.None;
		}
	}
}
