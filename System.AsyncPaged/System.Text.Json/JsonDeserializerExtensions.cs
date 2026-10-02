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
using System.Runtime.ExceptionServices;
using System.Text.Json.Serialization.Metadata;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Text.Json;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides extension methods for deserializing UTF-8 encoded JSON data into asynchronous paged enumerables using
/// System.Text.Json.
/// </summary>
/// <remarks>These extension methods enable efficient, asynchronous deserialization of large or streaming JSON
/// payloads into paged enumerables, supporting both PipeReader and Stream sources. The methods offer flexibility in
/// specifying serialization options or type metadata, and can handle top-level JSON values or collections. Use these
/// methods to process JSON data in a memory-efficient, non-blocking manner, especially when working with large datasets
/// or data streams.</remarks>
public static class JsonDeserializerExtensions
{
	/// <summary>
	/// Extension methods for the <see cref="JsonSerializer"/> class.
	/// </summary>
	extension(JsonSerializer)
	{

		/// <summary>
		/// Deserializes a UTF-8 encoded JSON stream into an asynchronous paged enumerable of values.
		/// </summary>
		/// <remarks>The returned enumerable owns the stream: it is closed when the enumeration of the items ends (at the
		/// end, on a failure, or when the enumerator is disposed early) or when the enumerable is disposed, whichever
		/// comes first.</remarks>
		/// <typeparam name="TValue">The type of objects to deserialize from the JSON data.</typeparam>
		/// <param name="utf8Json">The stream that provides the UTF-8 encoded JSON data to be deserialized.</param>
		/// <param name="jsonTypeInfo">Metadata used to control the deserialization of objects of type TValue.</param>
		/// <param name="strategy">The pagination strategy to use when deserializing the JSON data.</param>
		/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous operation.</param>
		/// <returns>An asynchronous paged enumerable that yields deserialized objects of type TValue from the provided JSON
		/// data. If the input contains no data, the enumerable will be empty.</returns>
		/// <exception cref="ArgumentNullException">Thrown when <paramref name="utf8Json"/> or <paramref name="jsonTypeInfo"/> is null.</exception>
		/// <exception cref="OperationCanceledException">Thrown when the operation is canceled.</exception>
		public static IAsyncPagedEnumerable<TValue?> DeserializeAsyncPagedEnumerable<TValue>(
			Stream utf8Json,
			JsonTypeInfo<TValue> jsonTypeInfo,
			PaginationStrategy strategy = PaginationStrategy.Manual,
			CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(utf8Json);
			ArgumentNullException.ThrowIfNull(jsonTypeInfo);

			return DeserializeAsyncPagedEnumerable(
				utf8Json: utf8Json, topLevelValues: false, jsonTypeInfo: jsonTypeInfo, strategy: strategy,
				cancellationToken: cancellationToken);
		}

		/// <summary>
		/// Deserializes a UTF-8 encoded JSON stream into an asynchronous paged enumerable of elements of type TValue.
		/// </summary>
		/// <remarks>The returned enumerable reads and deserializes items from the stream as they are
		/// requested, enabling efficient processing of large or paged JSON datasets. The returned enumerable owns
		/// the stream: it is closed when the enumeration of the items ends (at the end, on a failure, or when the
		/// enumerator is disposed early) or when the enumerable is disposed, whichever comes first.</remarks>
		/// <typeparam name="TValue">The type of elements to deserialize from the JSON stream.</typeparam>
		/// <param name="utf8Json">The stream containing UTF-8 encoded JSON data representing a paged collection of TValue elements. Must not
		/// be null.</param>
		/// <param name="topLevelValues">true to deserialize values from the top-level of the JSON array or object; otherwise, false to use the
		/// normal deserialization behavior.</param>
		/// <param name="jsonTypeInfo">Metadata used to control the deserialization of objects of type TValue.</param>
		/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous enumeration operation.</param>
		/// <param name="strategy">The pagination strategy to use when deserializing the JSON data.</param>
		/// <returns>An asynchronous paged enumerable that yields deserialized TValue elements from the provided JSON stream.</returns>
		/// <exception cref="ArgumentNullException">Thrown when <paramref name="utf8Json"/> or <paramref name="jsonTypeInfo"/> is null.</exception>
		/// <exception cref="OperationCanceledException">Thrown when the operation is canceled.</exception>
		public static IAsyncPagedEnumerable<TValue?> DeserializeAsyncPagedEnumerable<TValue>(
			Stream utf8Json,
			bool topLevelValues,
			JsonTypeInfo<TValue> jsonTypeInfo,
			PaginationStrategy strategy = PaginationStrategy.Manual,
			CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(utf8Json);
			ArgumentNullException.ThrowIfNull(jsonTypeInfo);

			return DeserializeAsyncPagedEnumerableCore(utf8Json, jsonTypeInfo, topLevelValues, strategy,
				cancellationToken);
		}


		/// <summary>
		/// Deserializes a UTF-8 encoded JSON pipe reader into an asynchronous paged enumerable of values.
		/// </summary>
		/// <typeparam name="TValue">The type of objects to deserialize from the JSON data.</typeparam>
		/// <param name="utf8Json">The pipe reader that provides the UTF-8 encoded JSON data to be deserialized.</param>
		/// <param name="jsonTypeInfo">Metadata used to control the deserialization of objects of type TValue.</param>
		/// <param name="strategy">The pagination strategy to use when deserializing the JSON data.</param>
		/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous operation.</param>
		/// <returns>An asynchronous paged enumerable that yields deserialized objects of type TValue from the provided JSON
		/// data. If the input contains no data, the enumerable will be empty.</returns>
		/// <exception cref="ArgumentNullException">Thrown when <paramref name="utf8Json"/> or <paramref name="jsonTypeInfo"/> is null.</exception>
		/// <exception cref="OperationCanceledException">Thrown when the operation is canceled.</exception>
		public static IAsyncPagedEnumerable<TValue?> DeserializeAsyncPagedEnumerable<TValue>(
			PipeReader utf8Json,
			JsonTypeInfo<TValue> jsonTypeInfo,
			PaginationStrategy strategy = PaginationStrategy.Manual,
			CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(utf8Json);
			ArgumentNullException.ThrowIfNull(jsonTypeInfo);

			return DeserializeAsyncPagedEnumerable(
				utf8Json: utf8Json, topLevelValues: false, jsonTypeInfo: jsonTypeInfo, strategy: strategy,
				cancellationToken: cancellationToken);
		}

		/// <summary>
		/// Deserializes a UTF-8 encoded JSON pipe reader into an asynchronous paged enumerable of elements of type TValue.
		/// </summary>
		/// <remarks>The returned enumerable reads and deserializes items from the pipe reader as they are
		/// requested, enabling efficient processing of large or paged JSON datasets. The caller is responsible for
		/// disposing the pipe reader when enumeration is complete.</remarks>
		/// <typeparam name="TValue">The type of elements to deserialize from the JSON pipe reader.</typeparam>
		/// <param name="utf8Json">The pipe reader containing UTF-8 encoded JSON data representing a paged collection of TValue elements. Must not
		/// be null.</param>
		/// <param name="topLevelValues">true to deserialize values from the top-level of the JSON array or object; otherwise, false to use the
		/// normal deserialization behavior.</param>
		/// <param name="jsonTypeInfo">Metadata used to control the deserialization of objects of type TValue.</param>
		/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous enumeration operation.</param>
		/// <param name="strategy">The pagination strategy to use when deserializing the JSON data.</param>
		/// <returns>An asynchronous paged enumerable that yields deserialized TValue elements from the provided JSON stream.</returns>
		/// <exception cref="ArgumentNullException">Thrown when <paramref name="utf8Json"/> or <paramref name="jsonTypeInfo"/> is null.</exception>
		/// <exception cref="OperationCanceledException">Thrown when the operation is canceled.</exception>
		public static IAsyncPagedEnumerable<TValue?> DeserializeAsyncPagedEnumerable<TValue>(
			PipeReader utf8Json,
			bool topLevelValues,
			JsonTypeInfo<TValue> jsonTypeInfo,
			PaginationStrategy strategy = PaginationStrategy.Manual,
			CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(utf8Json);
			ArgumentNullException.ThrowIfNull(jsonTypeInfo);

			return DeserializeAsyncPagedEnumerableCore(utf8Json, jsonTypeInfo, topLevelValues, strategy,
				cancellationToken, ownsPipeReader: false);
		}
	}

	private static OwningAsyncPagedEnumerable<TValue?> DeserializeAsyncPagedEnumerableCore<TValue>(
		Stream utf8Json,
		JsonTypeInfo<TValue> jsonTypeInfo,
		bool topLevelValues,
		PaginationStrategy strategy,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(utf8Json);
		ArgumentNullException.ThrowIfNull(jsonTypeInfo);

		// The reader owns the stream. The items iterator completes it once the items have been enumerated to the
		// end; the wrapper completes it when the sequence is disposed, so a sequence whose items are never
		// enumerated does not keep the stream open. Completing a reader twice is a no-op.
		var reader = PipeReader.Create(
			utf8Json,
			new StreamPipeReaderOptions(
				bufferSize: 32 * 1024,
				minimumReadSize: 4 * 1024,
				useZeroByteReads: true,
				leaveOpen: false));

		IAsyncPagedEnumerable<TValue?> inner = DeserializeAsyncPagedEnumerableCore(reader, jsonTypeInfo,
			topLevelValues, strategy, cancellationToken, ownsPipeReader: true);

		return new OwningAsyncPagedEnumerable<TValue?>(inner, reader);
	}

	private static ReadOnlySpan<byte> PaginationPropertyNameUtf8 => "pagination"u8;
	private static ReadOnlySpan<byte> ItemsPropertyNameUtf8 => "items"u8;

	private static IAsyncPagedEnumerable<TValue?> DeserializeAsyncPagedEnumerableCore<TValue>(
		PipeReader utf8Json,
		JsonTypeInfo<TValue> jsonTypeInfo,
		bool topLevelValues,
		PaginationStrategy strategy,
		CancellationToken cancellationToken,
		bool ownsPipeReader = false)
	{
		ArgumentNullException.ThrowIfNull(utf8Json);
		ArgumentNullException.ThrowIfNull(jsonTypeInfo);

		PagedJsonParser<TValue> parser = new(utf8Json, jsonTypeInfo, topLevelValues, ownsPipeReader);

		return AsyncPagedEnumerable.Create(
			parser.ReadItemsAsync(cancellationToken),
			parser.ReadPaginationAsync,
			strategy);
	}

	/// <summary>
	/// The single parser behind a paged JSON sequence: the items and the pagination are read by the same code,
	/// from the same pipe position, whichever consumer asks first.
	/// </summary>
	/// <remarks>
	/// <para>A <see cref="PipeReader"/> has one read position, so the items iterator and the pagination request
	/// share one parse: a pagination request does not skip over the items to reach its property, whether the body
	/// places <c>pagination</c> before or after <c>items</c>, and whether it is asked before, during or after the
	/// enumeration.</para>
	/// <para>Every read goes through <see cref="PumpAsync"/>, which parses one buffer of the root object: items it
	/// meets are queued for the iterator, the root <c>pagination</c> value is kept. Only properties of the root object
	/// are recognised. Every value is taken whole or not at all: when a buffer ends inside one, the reader is rewound
	/// to the token that started it (property name included) and the next buffer parses it again.</para>
	/// <para>A root array is read as the items only with <c>topLevelValues</c>; otherwise it is not a paged body and
	/// the enumeration throws <see cref="JsonException"/>.</para>
	/// <para>All parser state is accessed under one gate; the pagination, once read, is published as an immutable
	/// reference. The items can be enumerated once: the input is a stream.</para>
	/// </remarks>
	[Diagnostics.CodeAnalysis.SuppressMessage(
		"Design",
		"CA1001:Types that own disposable fields should be disposable",
		Justification = "The parser's lifetime is the returned sequence's, which has no disposal hook reaching " +
			"here. SemaphoreSlim allocates no unmanaged resource unless AvailableWaitHandle is read, which it " +
			"is not, so collection is sufficient.")]
	private sealed class PagedJsonParser<TValue>(
		PipeReader utf8Json,
		JsonTypeInfo<TValue> jsonTypeInfo,
		bool topLevelValues,
		bool ownsPipeReader)
	{
		private readonly SemaphoreSlim _gate = new(1, 1);
		private readonly Queue<TValue?> _pending = new();
		private JsonReaderState _state = new(new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip });
		private StrongBox<Pagination>? _pagination;
		private bool _insideItemsArray;
		private bool _rootIsArray;
		private bool _completed;
		private bool _started;
		private bool _readerReleased;
		private Exception? _failure;

		public async IAsyncEnumerable<TValue?> ReadItemsAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
		{
			try
			{
				while (true)
				{
					cancellationToken.ThrowIfCancellationRequested();

					using PooledList<TValue?> batch = new(initialCapacity: 8);
					bool finished;

					await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
					try
					{
						if (_pending.Count == 0 && !_completed)
						{
							await PumpAsync(cancellationToken).ConfigureAwait(false);
						}

						while (_pending.TryDequeue(out TValue? item))
						{
							batch.Add(item);
						}

						finished = _completed;
					}
					finally
					{
						_ = _gate.Release();
					}

					for (int i = 0; i < batch.Count; i++)
					{
						yield return batch[i];
					}

					if (finished && batch.Count == 0)
					{
						break;
					}
				}

				if (_failure is not null)
				{
					ExceptionDispatchInfo.Throw(_failure);
				}
			}
			finally
			{
				// The iterator is the reader's consumer: when it stops, early or not, an owned reader is completed. A
				// pagination request after that returns what was read, or Empty. Under the gate: a pagination pump in
				// progress on another thread must not see the reader completed under it.
				await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
				try
				{
					await ReleaseReaderAsync().ConfigureAwait(false);
				}
				finally
				{
					_ = _gate.Release();
				}
			}
		}

		public async ValueTask<Pagination> ReadPaginationAsync(CancellationToken cancellationToken)
		{
			if (Volatile.Read(ref _pagination) is { } known)
			{
				return known.Value;
			}

			await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
			try
			{
				while (true)
				{
					if (_pagination is { } found)
					{
						return found.Value;
					}

					// A parse failure is reported to whichever consumer asks next, not turned into an empty pagination.
					if (_failure is not null)
					{
						ExceptionDispatchInfo.Throw(_failure);
					}

					if (_rootIsArray || _completed || _readerReleased)
					{
						return Pagination.Empty;
					}

					await PumpAsync(cancellationToken).ConfigureAwait(false);
				}
			}
			finally
			{
				_ = _gate.Release();
			}
		}

		/// <summary>Parses the next buffer of the input. Called under the gate.</summary>
		private async ValueTask PumpAsync(CancellationToken cancellationToken)
		{
			if (_readerReleased)
			{
				_completed = true;
				return;
			}

			ReadResult result = await utf8Json.ReadAsync(cancellationToken).ConfigureAwait(false);
			ReadOnlySequence<byte> buffer = result.Buffer;
			bool needMoreData = false;

			// An empty body is an empty page: no items, no pagination (a 200 with an empty chunked body).
			if (result.IsCompleted && buffer.IsEmpty && !_started)
			{
				utf8Json.AdvanceTo(buffer.End);
				_completed = true;
				await ReleaseReaderAsync().ConfigureAwait(false);
				return;
			}

			// A parse failure is recorded and the input marked consumed, so the next consumer reports it rather than
			// reading a pipe that was never advanced.
			try
			{
				needMoreData = Parse(buffer, result.IsCompleted);
			}
			catch (Exception exception)
			{
				// Any failure (a malformed document, a Pagination value out of range, an item's constructor) is
				// recorded; the block rethrows it.
				_failure = exception;
				_completed = true;
				utf8Json.AdvanceTo(buffer.End);
				await ReleaseReaderAsync().ConfigureAwait(false);
				throw;
			}

			if (_completed)
			{
				await ReleaseReaderAsync().ConfigureAwait(false);
				return;
			}

			if (result.IsCompleted)
			{
				if (needMoreData)
				{
					_failure = new JsonException("Incomplete JSON data encountered while deserializing paged items.");
				}

				_completed = true;
				await ReleaseReaderAsync().ConfigureAwait(false);
			}
		}

		/// <summary>Parses <paramref name="buffer"/>, advances the pipe to what was consumed; true when a value is cut
		/// by the end of the buffer. Called under the gate.</summary>
		private bool Parse(ReadOnlySequence<byte> buffer, bool isFinalBlock)
		{
			var reader = new Utf8JsonReader(buffer, isFinalBlock, _state);
			bool needMoreData = false;

			if (_insideItemsArray)
			{
				if (TryReadArrayItems(ref reader, buffer, jsonTypeInfo, _pending))
				{
					_insideItemsArray = false;
				}
				else
				{
					needMoreData = true;
				}
			}

			while (!needMoreData && !_completed)
			{
				Utf8JsonReader tokenStart = reader;

				if (!reader.Read())
				{
					break;
				}

				_started = true;

				if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1)
				{
					if (reader.ValueTextEquals(PaginationPropertyNameUtf8))
					{
						if (!reader.Read()
							|| !TryDeserializeValue(ref reader, buffer, PaginationJsonContext.Default.Pagination, out Pagination pagination))
						{
							reader = tokenStart;
							needMoreData = true;
							break;
						}

						Volatile.Write(ref _pagination, new StrongBox<Pagination>(pagination));
					}
					else if (reader.ValueTextEquals(ItemsPropertyNameUtf8))
					{
						if (!reader.Read())
						{
							reader = tokenStart;
							needMoreData = true;
							break;
						}

						if (reader.TokenType == JsonTokenType.StartArray)
						{
							// The array is read element by element: it can be far larger than a buffer.
							if (!TryReadArrayItems(ref reader, buffer, jsonTypeInfo, _pending))
							{
								_insideItemsArray = true;
								needMoreData = true;
								break;
							}
						}
						else if (!reader.TrySkip())
						{
							reader = tokenStart;
							needMoreData = true;
							break;
						}
					}
					else if (!reader.TrySkip())
					{
						reader = tokenStart;
						needMoreData = true;
						break;
					}
				}
				else if (reader.TokenType == JsonTokenType.StartArray && reader.CurrentDepth == 0)
				{
					if (!topLevelValues)
					{
						_failure = new JsonException(
							"A paged JSON body must be an object with an \"items\" array (and an optional \"pagination\"); " +
							"its root is an array. Read a root array with topLevelValues: true.");
						_completed = true;
						break;
					}

					_rootIsArray = true;

					if (!TryReadArrayItems(ref reader, buffer, jsonTypeInfo, _pending))
					{
						_insideItemsArray = true;
						needMoreData = true;
						break;
					}
				}
				else if (reader.CurrentDepth == 0
					&& reader.TokenType is not (JsonTokenType.StartObject or JsonTokenType.EndObject))
				{
					// A string, a number, true, false or null: not a paged body, reported rather than read as zero items.
					_failure = new JsonException(
						$"A paged JSON body must be an object with an \"items\" array; its root is a {reader.TokenType} value.");
					_completed = true;
					break;
				}
			}

			_state = reader.CurrentState;
			utf8Json.AdvanceTo(buffer.GetPosition(reader.BytesConsumed), buffer.End);
			return needMoreData;
		}

		private async ValueTask ReleaseReaderAsync()
		{
			if (_readerReleased)
			{
				return;
			}

			_readerReleased = true;

			// Only a reader this call created is completed: the PipeReader overload borrows the caller's
			// (for instance HttpContext.Request.BodyReader).
			if (ownsPipeReader)
			{
				await utf8Json.CompleteAsync(_failure).ConfigureAwait(false);
			}
		}
	}

	private static bool TryReadArrayItems<TValue>(
		ref Utf8JsonReader reader,
		ReadOnlySequence<byte> buffer,
		JsonTypeInfo<TValue> jsonTypeInfo,
		Queue<TValue?> items)
	{
		while (true)
		{
			// Snapshot before each element. Reading its opening token already moves the reader, so a
			// buffer that ends mid-element would otherwise leave the caller advancing past that
			// token: the next read then resumes inside the element and parses its first property as
			// if it were the element itself. Utf8JsonReader is a struct, so restoring the copy
			// rewinds both the position and the reader state to the element's first byte.
			Utf8JsonReader elementStart = reader;

			if (!reader.Read())
			{
				reader = elementStart;
				return false;
			}

			if (reader.TokenType == JsonTokenType.EndArray)
			{
				return true;
			}

			if (!TryDeserializeValue(ref reader, buffer, jsonTypeInfo, out TValue? value))
			{
				reader = elementStart;
				return false;
			}

			items.Enqueue(value);
		}
	}

	private static bool TryDeserializeValue<TValue>(
		ref Utf8JsonReader reader,
		ReadOnlySequence<byte> buffer,
		JsonTypeInfo<TValue> jsonTypeInfo,
		out TValue? value)
	{
		Utf8JsonReader lookahead = reader;

		if (!lookahead.TrySkip())
		{
			value = default;
			return false;
		}

		SequencePosition start = buffer.GetPosition(reader.TokenStartIndex);
		SequencePosition end = buffer.GetPosition(lookahead.BytesConsumed);
		ReadOnlySequence<byte> slice = buffer.Slice(start, end);

		var valueReader = new Utf8JsonReader(slice, isFinalBlock: true, state: default);
		value = JsonSerializer.Deserialize(ref valueReader, jsonTypeInfo);

		reader = lookahead;
		return true;
	}

	/// <summary>Pooled list to avoid per-buffer allocations while remaining safe across async yields.</summary>
	private sealed class PooledList<T>(int initialCapacity = 8) : IDisposable
	{
		private T[] _array = ArrayPool<T>.Shared.Rent(Math.Max(1, initialCapacity));
		private int _count;

		public int Count => _count;

		public T this[int index] => _array[index];

		public void Add(T item)
		{
			if (_count == _array.Length)
			{
				Grow();
			}

			_array[_count++] = item;
		}

		private void Grow()
		{
			T[] newArray = ArrayPool<T>.Shared.Rent(_array.Length * 2);
			Array.Copy(_array, 0, newArray, 0, _count);
			ArrayPool<T>.Shared.Return(_array, RuntimeHelpers.IsReferenceOrContainsReferences<T>());
			_array = newArray;
		}

		public void Dispose()
		{
			T[] array = _array;
			_array = [];
			int count = _count;
			_count = 0;

			// Clear references before returning to pool to avoid holding onto objects
			if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
			{
				Array.Clear(array, 0, count);
			}

			ArrayPool<T>.Shared.Return(array, clearArray: false); // Already cleared above if needed
		}
	}
}
