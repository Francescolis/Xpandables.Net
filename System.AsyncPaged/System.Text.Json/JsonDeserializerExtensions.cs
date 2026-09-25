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
		/// the stream: it is closed when the items have been enumerated to the end or when the enumerable is
		/// disposed, whichever comes first.</remarks>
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
		// enumerated no longer keeps the stream open. Completing a reader twice is a no-op.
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

	[Diagnostics.CodeAnalysis.SuppressMessage(
		"Reliability",
		"CA2000:Dispose objects before losing scope",
		Justification = "The gate's lifetime is the returned sequence's, which has no disposal hook reaching " +
			"here. SemaphoreSlim allocates no unmanaged resource unless AvailableWaitHandle is read, which it " +
			"is not, so collection is sufficient.")]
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

		Pagination? paginationCache = null;

		// A PipeReader has exactly one read position, so the items iterator and the pagination
		// factory cannot each drive their own. They previously did — separate JsonReaderState values,
		// independent ReadAsync/AdvanceTo calls on the same pipe — which corrupted the parse whenever
		// pagination was requested after enumeration had begun. That is the normal case: the
		// serializer and AsyncPagedResult both ask for pagination while streaming.
		//
		// Both now share one reader state behind one gate. Because the wire format places
		// "pagination" before "items", a pagination request that arrives first consumes only the
		// leading property and leaves the position ready for the items iterator to continue.
		JsonReaderState sharedState = new(new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip });
		SemaphoreSlim readerGate = new(1, 1);

		// True when a read ended in the middle of the items array. The property name that opened the
		// array belongs to an earlier buffer, so the token loop below - which only enters the array
		// through that property name - would walk over the remaining elements matching nothing and
		// drop them silently. Whether this happens at all depends on where the transport splits the
		// body, which is why it showed up as "the list sometimes loses its tail".
		bool insideItemsArray = false;

		// True when the items property name was consumed but its opening bracket had not arrived
		// yet. Without it the resume sees a bare StartArray, which the token loop below only handles
		// for top-level payloads - so the whole array would be skipped.
		bool awaitingItemsArray = false;

		async IAsyncEnumerable<TValue?> ItemsIterator(
			[EnumeratorCancellation] CancellationToken ct = default)
		{
			ExceptionDispatchInfo? failure = null;

			try
			{
				while (true)
				{
					ct.ThrowIfCancellationRequested();

					// Buffer parsed items for this read before yielding (so Utf8JsonReader doesn't cross yields).
					using PooledList<TValue?> items = new(initialCapacity: 8);

					bool needMoreData;
					bool isCompleted;

					await readerGate.WaitAsync(ct).ConfigureAwait(false);
					try
					{
						ReadResult result = await utf8Json.ReadAsync(ct).ConfigureAwait(false);
						ReadOnlySequence<byte> buffer = result.Buffer;
						isCompleted = result.IsCompleted;

						var reader = new Utf8JsonReader(buffer, result.IsCompleted, sharedState);
						needMoreData = false;

						if (insideItemsArray)
						{
							if (TryReadArrayItems(ref reader, buffer, jsonTypeInfo, items))
							{
								insideItemsArray = false;
							}
							else
							{
								needMoreData = true;
							}
						}
						else if (awaitingItemsArray)
						{
							// Snapshot before consuming the value's first token. A failed TrySkip below restores
							// only to here (its own restore target), not to before the "items" property name -
							// which was committed on an earlier read and will not reappear. Without rewinding
							// here too, a split inside a non-array items value would commit past its opening
							// token and the next read would treat the value's own nested property names as
							// top-level, the same corruption the "pagination" and unknown-property rewinds
							// already guard against.
							Utf8JsonReader beforeValue = reader;

							if (!reader.Read())
							{
								needMoreData = true;
							}
							else if (reader.TokenType == JsonTokenType.StartArray)
							{
								awaitingItemsArray = false;

								if (!TryReadArrayItems(ref reader, buffer, jsonTypeInfo, items))
								{
									insideItemsArray = true;
									needMoreData = true;
								}
							}
							else if (!reader.TrySkip())
							{
								reader = beforeValue;
								needMoreData = true;
							}
							else
							{
								awaitingItemsArray = false;
							}
						}

						while (!needMoreData)
						{
							Utf8JsonReader beforeToken = reader;
							if (!reader.Read())
							{
								break;
							}

							if (reader.TokenType == JsonTokenType.PropertyName)
							{
								// Depth 1 is the root object's own properties. A property nested deeper that
								// merely shares the "pagination"/"items" name - inside some other property's
								// object value - is not the one this reader is looking for; falling through to
								// the unknown-property skip below leaves it alone instead of misreading it.
								bool isTopLevelProperty = reader.CurrentDepth == 1;

								if (isTopLevelProperty && reader.ValueTextEquals(PaginationPropertyNameUtf8))
								{
									if (!TryReadPagination(ref reader, buffer, beforeToken, out Pagination paginationValue))
									{
										needMoreData = true;
										break;
									}

									paginationCache = paginationValue;
								}
								else if (isTopLevelProperty && reader.ValueTextEquals(ItemsPropertyNameUtf8))
								{
									if (!reader.Read())
									{
										awaitingItemsArray = true;
										needMoreData = true;
										break;
									}

									if (reader.TokenType == JsonTokenType.StartArray)
									{
										if (!TryReadArrayItems(ref reader, buffer, jsonTypeInfo, items))
										{
											insideItemsArray = true;
											needMoreData = true;
											break;
										}
									}
									else
									{
										// reader.Read() above already consumed the value's opening token (e.g. its
										// "{"), so a failed TrySkip below restores only to there - not to before
										// the "items" property name, which was already read and would not
										// reappear on the next read. Rewinding to beforeToken, captured before the
										// name, makes the whole "items": value be read again from scratch.
										if (!reader.TrySkip())
										{
											reader = beforeToken;
											needMoreData = true;
											break;
										}
									}
								}
								else
								{
									// Same rewind, for a value under a property name this reader does not recognize.
									if (!reader.TrySkip())
									{
										reader = beforeToken;
										needMoreData = true;
										break;
									}
								}
							}
							else if (topLevelValues && reader.TokenType == JsonTokenType.StartArray)
							{
								if (!TryReadArrayItems(ref reader, buffer, jsonTypeInfo, items))
								{
									insideItemsArray = true;
									needMoreData = true;
									break;
								}
							}

							if (needMoreData)
							{
								break;
							}
						}

						sharedState = reader.CurrentState;
						SequencePosition consumed = buffer.GetPosition(reader.BytesConsumed);
						utf8Json.AdvanceTo(consumed, buffer.End);
					}
					finally
					{
						_ = readerGate.Release();
					}

					for (int i = 0; i < items.Count; i++)
					{
						yield return items[i];
					}

					if (needMoreData)
					{
						if (isCompleted)
						{
							failure = ExceptionDispatchInfo.Capture(new JsonException(
								"Incomplete JSON data encountered while deserializing paged items."));
							break;
						}

						continue;
					}

					if (isCompleted)
					{
						break;
					}

					// No buffered items this iteration, continue reading.
				}
			}
			finally
			{
				// Complete exactly once, and only when this call owns the reader. Completing inside
				// the loop as well meant the owned path completed twice, and the borrowed path
				// completed a reader belonging to the caller — for the PipeReader overload that is
				// something like HttpContext.Request.BodyReader.
				if (ownsPipeReader)
				{
					await utf8Json.CompleteAsync(failure?.SourceException).ConfigureAwait(false);
				}
			}

			failure?.Throw();
		}

		async ValueTask<Pagination> PaginationFactory(CancellationToken ct)
		{
			if (paginationCache is { } cached)
			{
				return cached;
			}

			await readerGate.WaitAsync(ct).ConfigureAwait(false);
			try
			{
				// The items iterator may have parsed it while this call waited for the gate.
				if (paginationCache is { } populated)
				{
					return populated;
				}

				while (true)
				{
					ct.ThrowIfCancellationRequested();

					ReadResult result = await utf8Json.ReadAsync(ct).ConfigureAwait(false);
					ReadOnlySequence<byte> buffer = result.Buffer;

					// The shared state, so the position this scan leaves behind is the one the items
					// iterator resumes from.
					var reader = new Utf8JsonReader(buffer, result.IsCompleted, sharedState);

					Pagination? found = null;

					while (true)
					{
						Utf8JsonReader beforeToken = reader;
						if (!reader.Read())
						{
							break;
						}

						// Depth 1 only: a "pagination" nested inside some other top-level property's object
						// value - a property that comes before the real one - must not be mistaken for it.
						if (reader.TokenType == JsonTokenType.PropertyName
							&& reader.CurrentDepth == 1
							&& reader.ValueTextEquals(PaginationPropertyNameUtf8))
						{
							if (TryReadPagination(ref reader, buffer, beforeToken, out Pagination paginationValue))
							{
								found = paginationValue;
							}

							break;
						}
					}

					sharedState = reader.CurrentState;
					SequencePosition consumed = buffer.GetPosition(reader.BytesConsumed);
					utf8Json.AdvanceTo(consumed, buffer.End);

					if (found is not null)
					{
						paginationCache = found;
						return found.Value;
					}

					if (result.IsCompleted)
					{
						return Pagination.Empty;
					}
				}
			}
			finally
			{
				_ = readerGate.Release();
			}
		}

		return AsyncPagedEnumerable.Create(
			ItemsIterator(cancellationToken),
			PaginationFactory,
			strategy);
	}

	/// <summary>
	/// Reads the value of the <c>pagination</c> property whose name the reader has just read.
	/// </summary>
	/// <remarks>
	/// When the value is not complete in <paramref name="buffer"/>, the reader is rewound to
	/// <paramref name="beforeName"/>, the copy taken before the property name was read, and <see langword="false"/>
	/// is returned. The caller then commits only up to the name, so the next read sees the name again together
	/// with the rest of the value. Committing past the name resumed inside the object, where the name never
	/// appears: the pagination was lost and, requested first, its scan walked over the items as well.
	/// </remarks>
	private static bool TryReadPagination(
		ref Utf8JsonReader reader,
		ReadOnlySequence<byte> buffer,
		Utf8JsonReader beforeName,
		out Pagination pagination)
	{
		if (reader.Read()
			&& TryDeserializeValue(ref reader, buffer, PaginationJsonContext.Default.Pagination, out pagination))
		{
			return true;
		}

		reader = beforeName;
		pagination = default;
		return false;
	}

	private static bool TryReadArrayItems<TValue>(
		ref Utf8JsonReader reader,
		ReadOnlySequence<byte> buffer,
		JsonTypeInfo<TValue> jsonTypeInfo,
		PooledList<TValue?> items)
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

			items.Add(value);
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
