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
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Text.Json;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides extension methods for the JsonSerializer class to simplify JSON <see cref="IAsyncPagedEnumerable{T}"/> serialization tasks.
/// </summary>
public static class JsonSerializerExtensions
{
	/// <summary>
	/// Extension methods for the <see cref="JsonSerializer"/> class.
	/// </summary>  
	extension(JsonSerializer)
	{
		/// <summary>
		/// Asynchronously serializes the elements of a paged asynchronous enumerable to JSON and writes the result to
		/// the specified PipeWriter.
		/// </summary>
		/// <typeparam name="TValue">The type of the elements in the paged enumerable to serialize.</typeparam>
		/// <param name="utf8Json">The PipeWriter to which the UTF-8 encoded JSON output will be written. Must not be null.</param>
		/// <param name="pagedEnumerable">The asynchronous paged enumerable whose elements will be serialized to JSON. Must not be null.</param>
		/// <param name="jsonTypeInfo">Metadata used to control the JSON serialization of elements of type TValue. Must not be null.</param>
		/// <param name="cancellationToken">A token to monitor for cancellation requests. The default value is None.</param>
		/// <returns>A task that represents the asynchronous serialization operation.</returns>
		public static Task SerializeAsyncPaged<TValue>(
			PipeWriter utf8Json,
			IAsyncPagedEnumerable<TValue> pagedEnumerable,
			JsonTypeInfo<TValue> jsonTypeInfo,
			CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(utf8Json);
			ArgumentNullException.ThrowIfNull(pagedEnumerable);
			ArgumentNullException.ThrowIfNull(jsonTypeInfo);

			return SerializeAsyncPagedCoreGenericAsync(
				utf8Json,
				pagedEnumerable,
				jsonTypeInfo,
				cancellationToken);
		}


		/// <summary>
		/// Asynchronously serializes the elements of a paged asynchronous enumerable to the specified stream in UTF-8
		/// encoded JSON format.
		/// </summary>
		/// <typeparam name="TValue">The type of the elements in the paged enumerable to serialize.</typeparam>
		/// <param name="utf8Json">The stream to which the JSON data will be written. The stream must be writable.</param>
		/// <param name="pagedEnumerable">The asynchronous paged enumerable whose elements will be serialized to JSON.</param>
		/// <param name="jsonTypeInfo">Metadata used to control the JSON serialization of elements of type TValue.</param>
		/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous operation.</param>
		/// <returns>A task that represents the asynchronous serialization operation.</returns>
		public static Task SerializeAsyncPaged<TValue>(
			Stream utf8Json,
			IAsyncPagedEnumerable<TValue> pagedEnumerable,
			JsonTypeInfo<TValue> jsonTypeInfo,
			CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(utf8Json);
			ArgumentNullException.ThrowIfNull(pagedEnumerable);
			ArgumentNullException.ThrowIfNull(jsonTypeInfo);

			return SerializeAsyncPagedToStreamAsync(
				utf8Json,
				pagedEnumerable,
				jsonTypeInfo,
				cancellationToken);
		}

		/// <summary>
		/// Asynchronously serializes a paged asynchronous enumerable to UTF-8 JSON using source-generated metadata from the provided context.
		/// </summary>
		/// <typeparam name="TValue">The type of the elements in the paged enumerable.</typeparam>
		/// <param name="utf8Json">The writer that receives UTF-8 JSON output.</param>
		/// <param name="pagedEnumerable">The asynchronous paged sequence to serialize.</param>
		/// <param name="context">The source-generated serialization context containing metadata for <typeparamref name="TValue"/>.</param>
		/// <param name="cancellationToken">A token that can be used to cancel the operation.</param>
		/// <returns>A task representing the asynchronous serialization operation.</returns>
		public static Task SerializeAsyncPaged<TValue>(
			PipeWriter utf8Json,
			IAsyncPagedEnumerable<TValue> pagedEnumerable,
			JsonSerializerContext context,
			CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(utf8Json);
			ArgumentNullException.ThrowIfNull(pagedEnumerable);
			ArgumentNullException.ThrowIfNull(context);

			JsonTypeInfo<TValue> jsonTypeInfo = GetRequiredTypeInfo<TValue>(context);

			return SerializeAsyncPagedCoreGenericAsync(
				utf8Json,
				pagedEnumerable,
				jsonTypeInfo,
				cancellationToken);
		}

		/// <summary>
		/// Asynchronously serializes a paged asynchronous enumerable to a stream using source-generated metadata from the provided context.
		/// </summary>
		/// <typeparam name="TValue">The type of the elements in the paged enumerable.</typeparam>
		/// <param name="utf8Json">The stream that receives UTF-8 JSON output.</param>
		/// <param name="pagedEnumerable">The asynchronous paged sequence to serialize.</param>
		/// <param name="context">The source-generated serialization context containing metadata for <typeparamref name="TValue"/>.</param>
		/// <param name="cancellationToken">A token that can be used to cancel the operation.</param>
		/// <returns>A task representing the asynchronous serialization operation.</returns>
		public static Task SerializeAsyncPaged<TValue>(
			Stream utf8Json,
			IAsyncPagedEnumerable<TValue> pagedEnumerable,
			JsonSerializerContext context,
			CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(utf8Json);
			ArgumentNullException.ThrowIfNull(pagedEnumerable);
			ArgumentNullException.ThrowIfNull(context);

			JsonTypeInfo<TValue> jsonTypeInfo = GetRequiredTypeInfo<TValue>(context);

			return SerializeAsyncPagedToStreamAsync(
				utf8Json,
				pagedEnumerable,
				jsonTypeInfo,
				cancellationToken);
		}
	}

	/// <summary>
	/// Resolves the metadata of <typeparamref name="T"/> from a source-generated context.
	/// </summary>
	/// <exception cref="InvalidOperationException">The context does not register <typeparamref name="T"/>.</exception>
	internal static JsonTypeInfo<T> GetRequiredTypeInfo<T>(JsonSerializerContext context) =>
		(JsonTypeInfo<T>)(context.GetTypeInfo(typeof(T))
			?? throw new InvalidOperationException(
				$"The type '{typeof(T)}' is not registered in the provided JsonSerializerContext."));

	private static async Task SerializeAsyncPagedToStreamAsync<T>(
		Stream stream,
		IAsyncPagedEnumerable<T> paged,
		JsonTypeInfo<T> jsonTypeInfo,
		CancellationToken cancellationToken)
	{
		// The writer belongs to this call: complete it on every path, or its pooled buffers leak whenever the
		// pagination, the enumeration or the serialization throws. The caller's stream stays open.
		PipeWriter pipeWriter = PipeWriter.Create(stream, new StreamPipeWriterOptions(leaveOpen: true));

		try
		{
			await SerializeAsyncPagedCoreGenericAsync(pipeWriter, paged, jsonTypeInfo, cancellationToken)
				.ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			await pipeWriter.CompleteAsync(exception).ConfigureAwait(false);
			throw;
		}

		await pipeWriter.CompleteAsync().ConfigureAwait(false);
	}

	private static async Task SerializeAsyncPagedCoreGenericAsync<T>(
		PipeWriter pipeWriter,
		IAsyncPagedEnumerable<T> paged,
		JsonTypeInfo<T> jsonTypeInfo,
		CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();

		JsonSerializerOptions serializerOptions = jsonTypeInfo.Options;
		JsonWriterOptions writerOptions = new()
		{
			Indented = serializerOptions.WriteIndented,
			Encoder = serializerOptions.Encoder,
			SkipValidation = !serializerOptions.WriteIndented
		};

		Pagination pagination = await paged
			.GetPaginationAsync(cancellationToken)
			.ConfigureAwait(false);

		IAsyncPagedEnumerator<T> enumerator = paged.GetAsyncEnumerator(cancellationToken);

		bool hasItem;
		try
		{
			hasItem = await enumerator.MoveNextAsync().ConfigureAwait(false);
		}
		catch
		{
			await enumerator.DisposeAsync().ConfigureAwait(false);
			throw;
		}

		try
		{
			using Utf8JsonWriter writer = new(pipeWriter, writerOptions);

			writer.WriteStartObject();
			writer.WritePropertyName("pagination"u8);
			JsonSerializer.Serialize(writer, pagination, PaginationJsonContext.Default.Pagination);

			writer.WritePropertyName("items"u8);
			writer.WriteStartArray();

			var flushStrategy = FlushStrategy.Create(pagination.TotalCount);
			int itemCount = 0;

			if (hasItem)
			{
				do
				{
					cancellationToken.ThrowIfCancellationRequested();

					JsonSerializer.Serialize(writer, enumerator.Current, jsonTypeInfo);
					itemCount++;

					if (flushStrategy.ShouldFlush(itemCount, writer.BytesPending))
					{
						await FlushToPipeAsync(writer, pipeWriter, cancellationToken).ConfigureAwait(false);
					}
				}
				while (await enumerator.MoveNextAsync().ConfigureAwait(false));
			}

			writer.WriteEndArray();
			writer.WriteEndObject();
			await FlushToPipeAsync(writer, pipeWriter, cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			await enumerator.DisposeAsync().ConfigureAwait(false);
		}
	}





	// Utf8JsonWriter.FlushAsync over a PipeWriter only advances the pipe (verified on .NET 10): the bytes become
	// readable - and reach the stream or the network - on PipeWriter.FlushAsync. Every flush point needs both,
	// or a batch flush buffers the whole response until the end.
	private static async ValueTask FlushToPipeAsync(
		Utf8JsonWriter writer,
		PipeWriter pipeWriter,
		CancellationToken cancellationToken)
	{
		await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
		await pipeWriter.FlushAsync(cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Provides adaptive flushing strategy based on dataset size and memory pressure.
	/// </summary>
	private readonly struct FlushStrategy
	{
		private const int s_defaultBatchSize = 100;
		private const int s_smallDatasetBatchSize = 200;
		private const int s_mediumDatasetBatchSize = 100;
		private const int s_largeDatasetBatchSize = 50;
		private const int s_veryLargeDatasetBatchSize = 25;
		private const int s_bytesPendingThreshold = 32_768; // 32KB

		private readonly long _batchSize;

		private FlushStrategy(long batchSize)
		{
			_batchSize = batchSize;
		}

		public static FlushStrategy Create(long? totalCount)
		{
			long batchSize = totalCount switch
			{
				null => s_defaultBatchSize,
				< 1_000 => s_smallDatasetBatchSize,
				< 10_000 => s_mediumDatasetBatchSize,
				< 100_000 => s_largeDatasetBatchSize,
				_ => s_veryLargeDatasetBatchSize
			};

			return new FlushStrategy(batchSize);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public readonly bool ShouldFlush(long itemCount, long bytesPending)
		{
			// Flush based on item count OR bytes pending (memory-aware)
			return itemCount % _batchSize == 0 || bytesPending > s_bytesPendingThreshold;
		}
	}
}
