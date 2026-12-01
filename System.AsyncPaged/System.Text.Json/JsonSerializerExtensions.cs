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
using System.Buffers;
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
		/// <remarks>
		/// Serialization flushes <paramref name="utf8Json"/> each time 16 KB are pending and before waiting for an item
		/// the source has not produced yet, so a streaming reader observes items as they are produced instead of only
		/// after the whole sequence is serialized (a source that waits before each item is flushed item by item). If the
		/// reader on the other end completes or cancels the pipe, the next flush detects it (<see cref="System.IO.Pipelines.FlushResult.IsCompleted"/> or
		/// <see cref="System.IO.Pipelines.FlushResult.IsCanceled"/>) and enumeration of
		/// <paramref name="pagedEnumerable"/> stops there: the remaining items and the closing JSON tokens are never
		/// written, and the returned task completes successfully - an abandoned reader is not an error. A move the source
		/// had already started is awaited first: the enumerator is never disposed while it runs. Until the first flush the
		/// output is held in a pooled buffer: a failure before it (the pagination, the source or the serialization of an
		/// item throwing) leaves <paramref name="utf8Json"/> untouched, without part of a body in it.
		/// </remarks>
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
		/// <remarks>
		/// Like the <see cref="PipeWriter"/> overload that takes a <see cref="JsonTypeInfo{T}"/> directly: a pipe
		/// reader that completes or cancels mid-stream stops enumeration at the next flush instead of
		/// throwing, and a failure before the first flush leaves <paramref name="utf8Json"/> untouched.
		/// </remarks>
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

	[Diagnostics.CodeAnalysis.SuppressMessage(
		"Reliability",
		"CA2012:Use ValueTasks correctly",
		Justification = "Each move is consumed once: awaited, after the flush its pending state calls for when it has not completed.")]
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

		// Until the first flush the JSON goes to a pooled buffer (DeferredPipeWriter), as System.Text.Json buffers what it
		// serializes to a stream: a failure before it leaves the pipe untouched. At the first flush the buffer moves into the
		// pipe and, in compact output, the writer is reset onto the pipe: the items after it are written straight into it.
		// A reset writer no longer knows it is inside the items array: the separator before its first item and the closing
		// "]}" are written by hand, and in between it separates the values it writes itself, as compact output separates
		// root values. Indented output cannot be reset that way (its separators and indentation follow the depth): it keeps
		// writing through the buffer, forwarded to the pipe.
		DeferredPipeWriter target = DeferredPipeWriter.Rent(pipeWriter);
		try
		{
			// Disposed at the end of this block, before the buffer is returned: its disposal commits its pending bytes to it.
			Utf8JsonWriter writer = new(target, writerOptions);
			await using ConfiguredAsyncDisposable disposeWriter = writer.ConfigureAwait(false);
			bool direct = false;
			bool separatorDue = false;

			// The bytes written before the writer was reset, and those written by hand since.
			long baseline = 0;

			writer.WriteStartObject();
			writer.WritePropertyName("pagination"u8);
			PaginationJson.Write(writer, pagination);

			writer.WritePropertyName("items"u8);
			writer.WriteStartArray();

			// The bytes written up to the last flush to the pipe.
			long flushed = 0;

			while (hasItem)
			{
				cancellationToken.ThrowIfCancellationRequested();

				if (separatorDue)
				{
					pipeWriter.Write(","u8);
					baseline++;
					separatorDue = false;
				}

				JsonSerializer.Serialize(writer, enumerator.Current, jsonTypeInfo);

				// Flushed by size, or before waiting for an item the source has not produced yet, so a reader sees the
				// items written while the source works. The writer hands its full buffers to its target by itself:
				// BytesCommitted counts them.
				long written = baseline + writer.BytesCommitted + writer.BytesPending;
				bool full = written - flushed >= FlushThreshold;
				ValueTask<bool> next = full ? default : enumerator.MoveNextAsync();
				if (full || (!next.IsCompleted && written > flushed))
				{
					FlushResult flushResult;
					try
					{
						await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
						if (!direct)
						{
							target.Forward();
							if (!writerOptions.Indented)
							{
								baseline += writer.BytesCommitted;
								writer.Reset(pipeWriter);
								direct = true;
								separatorDue = true;
							}
						}

						flushResult = await pipeWriter.FlushAsync(cancellationToken).ConfigureAwait(false);
					}
					catch when (!full)
					{
						// The move in progress ends before the enumerator is disposed; the flush's failure is the one
						// reported.
						await ((Task)next.AsTask()).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
						throw;
					}

					flushed = written;
					if (flushResult.IsCompleted || flushResult.IsCanceled)
					{
						// The reader on the other end of the pipe is gone (completed or canceled): serializing the rest
						// of the source would feed a dead pipe. A move in progress ends first (nobody reads its item
						// or its failure), then the enumeration stops; the closing tokens are skipped and the source is
						// disposed below: the consumer simply left.
						if (!full)
						{
							await ((Task)next.AsTask()).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
						}

						return;
					}
				}

				hasItem = await (full ? enumerator.MoveNextAsync() : next).ConfigureAwait(false);
			}

			if (direct)
			{
				await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
				pipeWriter.Write("]}"u8);
			}
			else
			{
				writer.WriteEndArray();
				writer.WriteEndObject();
				await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
				target.Forward();
			}

			_ = await pipeWriter.FlushAsync(cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			// The buffer returns its array (the bytes never forwarded are dropped), then the enumerator ends.
			DeferredPipeWriter.Return(target);
			await enumerator.DisposeAsync().ConfigureAwait(false);
		}
	}

	// The pending output past which the items are flushed: System.Text.Json's default buffer size.
	private const int FlushThreshold = 16_384;
}
