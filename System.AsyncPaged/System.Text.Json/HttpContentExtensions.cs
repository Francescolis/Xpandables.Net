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
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Net.Http.Json;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides extension methods for <see cref="HttpContent"/> that deserialize JSON payloads
/// into <see cref="IAsyncPagedEnumerable{T}"/> allowing incremental, paged consumption of
/// large responses without buffering the entire content in memory.
/// </summary>
public static class HttpContentExtensions
{
	/// <summary>
	/// Deserializes the HTTP JSON content into an <see cref="IAsyncPagedEnumerable{T}"/> using
	/// the provided <see cref="JsonTypeInfo{T}"/> metadata.
	/// </summary>
	/// <remarks>The content stream is opened on first use (the first pagination request or enumeration), with the
	/// token of that call; the items are read under the method's token and the enumeration's own. An unsupported <c>charset</c> throws
	/// <see cref="InvalidOperationException"/> on that first use.</remarks>
	/// <param name="content">The HTTP content to read and deserialize.</param>
	/// <param name="jsonTypeInfo">The type metadata to use when deserializing the JSON content.</param>
	/// <param name="strategy">The pagination strategy to use when deserializing the paged data.</param>
	/// <param name="readerOptions">The limits of the reader; <see langword="null"/> for <see cref="PagedJsonReaderOptions.Default"/>.</param>
	/// <param name="cancellationToken">The token of the returned sequence for its whole life: it cancels the reading of
	/// the items, whatever token a later call passes. <c>GetPaginationAsync</c> observes its own token only.</param>
	public static IAsyncPagedEnumerable<TValue?> ReadFromJsonAsAsyncPagedEnumerable<TValue>(this HttpContent content,
		JsonTypeInfo<TValue> jsonTypeInfo,
		PaginationStrategy strategy = PaginationStrategy.Manual,
		PagedJsonReaderOptions? readerOptions = null,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(content);
		ArgumentNullException.ThrowIfNull(jsonTypeInfo);

		return ReadFromJsonAsAsyncPagedEnumerableCore(content, jsonTypeInfo, strategy, readerOptions, cancellationToken);
	}

	/// <summary>
	/// Deserializes the HTTP JSON content into an <see cref="IAsyncPagedEnumerable{T}"/> using
	/// source-generated metadata from the provided <see cref="JsonSerializerContext"/>.
	/// </summary>
	/// <typeparam name="TValue">The type of elements to deserialize.</typeparam>
	/// <param name="content">The HTTP content to read and deserialize.</param>
	/// <param name="context">The source-generated JSON serialization context that contains metadata for <typeparamref name="TValue"/>.</param>
	/// <param name="strategy">The pagination strategy to use when deserializing the paged data.</param>
	/// <param name="readerOptions">The limits of the reader; <see langword="null"/> for <see cref="PagedJsonReaderOptions.Default"/>.</param>
	/// <param name="cancellationToken">The token of the returned sequence for its whole life: it cancels the reading of
	/// the items, whatever token a later call passes. <c>GetPaginationAsync</c> observes its own token only.</param>
	/// <remarks>As the overload taking a <see cref="JsonTypeInfo{T}"/>; the context must register
	/// <typeparamref name="TValue"/>, otherwise this call throws <see cref="InvalidOperationException"/>.</remarks>
	public static IAsyncPagedEnumerable<TValue?> ReadFromJsonAsAsyncPagedEnumerable<TValue>(this HttpContent content,
		JsonSerializerContext context,
		PaginationStrategy strategy = PaginationStrategy.Manual,
		PagedJsonReaderOptions? readerOptions = null,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(content);
		ArgumentNullException.ThrowIfNull(context);

		JsonTypeInfo<TValue> jsonTypeInfo = JsonSerializerExtensions.GetRequiredTypeInfo<TValue>(context);

		return ReadFromJsonAsAsyncPagedEnumerableCore(content, jsonTypeInfo, strategy, readerOptions, cancellationToken);
	}

	private static IAsyncPagedEnumerable<TValue?> ReadFromJsonAsAsyncPagedEnumerableCore<TValue>(
		HttpContent content,
		JsonTypeInfo<TValue> jsonTypeInfo,
		PaginationStrategy strategy,
		PagedJsonReaderOptions? readerOptions,
		CancellationToken cancellationToken)
	{
		return AsyncPagedEnumerable.Create<TValue?>(async ct =>
		{
			Stream contentStream = await GetContentStreamAsync(content, ct).ConfigureAwait(false);

			// The first use's token opens the body; the method's token is the sequence's for its whole life, as with the
			// Stream and PipeReader overloads. The sequence owns the content stream: disposing it releases the HTTP
			// response body.
			return JsonSerializer.DeserializeAsyncPagedEnumerable(contentStream, jsonTypeInfo, strategy, readerOptions, cancellationToken);
		});
	}

	/// <summary>
	/// Reads JSON Lines content (one JSON value per line) as an asynchronous paged enumerable whose pagination is
	/// <paramref name="pagination"/>.
	/// </summary>
	/// <remarks>JSON Lines carries no pagination: <c>HttpResponseMessage.ReadFromJsonAsAsyncPagedEnumerable</c> reads it from
	/// the response headers. The body is opened by the first use, transcoded to UTF-8 when its charset is another, and owned
	/// by the sequence.</remarks>
	/// <typeparam name="TValue">The type of the items.</typeparam>
	/// <param name="content">The content.</param>
	/// <param name="jsonTypeInfo">The metadata of the items.</param>
	/// <param name="pagination">The pagination of the sequence; <see langword="null"/> for <see cref="Pagination.Empty"/>.</param>
	/// <param name="strategy">The pagination strategy of the sequence.</param>
	/// <param name="cancellationToken">The token of the sequence's whole life.</param>
	/// <returns>The items, as they are read.</returns>
	public static IAsyncPagedEnumerable<TValue?> ReadFromJsonLinesAsAsyncPagedEnumerable<TValue>(this HttpContent content,
		JsonTypeInfo<TValue> jsonTypeInfo,
		Pagination? pagination = null,
		PaginationStrategy strategy = PaginationStrategy.Manual,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(content);
		ArgumentNullException.ThrowIfNull(jsonTypeInfo);

		return AsyncPagedEnumerable.Create<TValue?>(async ct =>
		{
			Stream contentStream = await GetContentStreamAsync(content, ct).ConfigureAwait(false);
			return JsonSerializer.DeserializeAsyncPagedLines(contentStream, jsonTypeInfo, pagination, strategy, cancellationToken);
		});
	}

	/// <summary>
	/// Reads JSON Lines content (one JSON value per line) as an asynchronous enumerable, through the .NET 11 top-level
	/// values of <see cref="JsonSerializer.DeserializeAsyncEnumerable{TValue}(Stream, JsonTypeInfo{TValue}, bool, CancellationToken)"/>.
	/// </summary>
	/// <remarks>The body is opened when the enumeration starts, transcoded to UTF-8 when its charset is another, and closed
	/// when it ends.</remarks>
	/// <typeparam name="TValue">The type of the items.</typeparam>
	/// <param name="content">The content.</param>
	/// <param name="jsonTypeInfo">The metadata of the items.</param>
	/// <param name="cancellationToken">The token of the enumeration.</param>
	/// <returns>The items, as they are read.</returns>
	public static IAsyncEnumerable<TValue?> ReadFromJsonLinesAsAsyncEnumerable<TValue>(this HttpContent content,
		JsonTypeInfo<TValue> jsonTypeInfo,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(content);
		ArgumentNullException.ThrowIfNull(jsonTypeInfo);

		return ReadLinesAsync(content, jsonTypeInfo, cancellationToken);

		static async IAsyncEnumerable<TValue?> ReadLinesAsync(
			HttpContent content,
			JsonTypeInfo<TValue> jsonTypeInfo,
			[System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
		{
			Stream contentStream = await GetContentStreamAsync(content, cancellationToken).ConfigureAwait(false);
			await using (contentStream.ConfigureAwait(false))
			{
				await foreach (TValue? item in JsonSerializer.DeserializeAsyncEnumerable(contentStream, jsonTypeInfo, topLevelValues: true, cancellationToken).ConfigureAwait(false))
				{
					yield return item;
				}
			}
		}
	}

	private static ValueTask<Stream> GetContentStreamAsync(HttpContent content, CancellationToken cancellationToken)
	{
		Task<Stream> task = content.ReadAsStreamAsync(cancellationToken);

		return GetEncoding(content) is Encoding sourceEncoding && sourceEncoding != Encoding.UTF8
			? GetTranscodingStreamAsync(task, sourceEncoding)
			: new(task);
	}

	private static async ValueTask<Stream> GetTranscodingStreamAsync(Task<Stream> task, Encoding sourceEncoding)
	{
		Stream contentStream = await task.ConfigureAwait(false);

		// Wrap content stream into a transcoding stream that buffers the data transcoded from the sourceEncoding to utf-8.
		return Encoding.CreateTranscodingStream(contentStream, innerStreamEncoding: sourceEncoding, outerStreamEncoding: Encoding.UTF8);
	}

	internal static Encoding? GetEncoding(HttpContent content)
	{
		Encoding? encoding = null;

		if (content.Headers.ContentType?.CharSet is string charset)
		{
			try
			{
				// Remove at most a single set of quotes.
				if (charset.Length > 2 && charset[0] == '\"' && charset[^1] == '\"')
				{
					encoding = Encoding.GetEncoding(charset[1..^1]);
				}
				else
				{
					encoding = Encoding.GetEncoding(charset);
				}
			}
			catch (ArgumentException e)
			{
				throw new InvalidOperationException($"The character set '{charset}' is not supported.", e);
			}
		}

		return encoding;
	}
}
