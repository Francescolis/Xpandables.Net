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
using System.Runtime.ExceptionServices;
using System.Text.Json.Serialization.Metadata;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Text.Json;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides extension methods for deserializing UTF-8 encoded JSON data into asynchronous paged enumerables using
/// System.Text.Json.
/// </summary>
/// <remarks>The body is <c>{"pagination":{…},"items":[…]}</c>, the format <see cref="JsonSerializerExtensions"/>
/// writes: an optional <c>pagination</c> first, <c>items</c> last, nothing else (or, with <c>topLevelValues</c>, a root
/// array of items). The items are read as they are enumerated, in one pass, by
/// <see cref="JsonSerializer.DeserializeAsyncEnumerable{TValue}(Stream, JsonTypeInfo{TValue}, CancellationToken)"/>; a
/// <see cref="Stream"/> or a <see cref="PipeReader"/> is read without being buffered whole.</remarks>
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
		/// <param name="topLevelValues">true to also read a root JSON array as the items (the pagination is then
		/// <see cref="Pagination.Empty"/>); false to read only a paged body, <c>{"pagination":{…},"items":[…]}</c>.</param>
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
		/// <param name="topLevelValues">true to also read a root JSON array as the items (the pagination is then
		/// <see cref="Pagination.Empty"/>); false to read only a paged body, <c>{"pagination":{…},"items":[…]}</c>.</param>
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

			// The reader is borrowed: the stream over it leaves it open, and the caller completes it.
			return DeserializeAsyncPagedEnumerableCore(utf8Json.AsStream(leaveOpen: true), jsonTypeInfo, topLevelValues,
				strategy, cancellationToken);
		}
	}

	[Diagnostics.CodeAnalysis.SuppressMessage(
		"Reliability",
		"CA2000:Dispose objects before losing scope",
		Justification = "Ownership passes to the returned sequence, whose disposal disposes the reader.")]
	private static AsyncPagedEnumerable<TValue?> DeserializeAsyncPagedEnumerableCore<TValue>(
		Stream utf8Json,
		JsonTypeInfo<TValue> jsonTypeInfo,
		bool topLevelValues,
		PaginationStrategy strategy,
		CancellationToken cancellationToken)
	{
		// The reader is the sequence's source and its owner: disposing the sequence releases the stream, whether
		// or not the items were enumerated.
		PagedJsonReader<TValue> reader = new(utf8Json, jsonTypeInfo, topLevelValues, cancellationToken);
		return new AsyncPagedEnumerable<TValue?>(reader, reader.ReadPaginationAsync, strategy, owner: reader);
	}

	/// <summary>
	/// Reads a paged body, <c>{"pagination":{…},"items":[…]}</c>: the header up to the items array here, the items
	/// array by <see cref="JsonSerializer.DeserializeAsyncEnumerable{TValue}(Stream, JsonTypeInfo{TValue}, CancellationToken)"/>
	/// in one pass.
	/// </summary>
	/// <remarks>
	/// <para>The body is frozen: <c>pagination</c> is optional and first, <c>items</c> is last, and the root object
	/// holds nothing else. With <c>topLevelValues</c>, a root array is the items. The header is read once, by whichever
	/// consumer asks first, and never reads past the opening bracket of the items, so a pagination request does not
	/// consume them.</para>
	/// <para>The items can be enumerated once (the input is a stream). Their failure is kept and reported to a later
	/// enumeration. The stream is released when the enumeration ends (at the end, on a failure, or when its enumerator
	/// is disposed) or when the sequence is disposed, whichever comes first.</para>
	/// </remarks>
	private sealed class PagedJsonReader<TValue>(
		Stream utf8Json,
		JsonTypeInfo<TValue> jsonTypeInfo,
		bool topLevelValues,
		CancellationToken creationToken) : IAsyncEnumerable<TValue?>, IAsyncDisposable
	{
		private const int InitialHeaderBufferSize = 4096;

		private readonly Lock _gate = new();
		private Task<Header>? _header;
		private byte[]? _buffer;
		private int _length;
		private int _enumerated;
		private int _released;
		private Exception? _failure;

		public IAsyncEnumerator<TValue?> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
			new ItemsEnumerator(this, cancellationToken);

		public async ValueTask<Pagination> ReadPaginationAsync(CancellationToken cancellationToken) =>
			(await GetHeaderAsync(cancellationToken).ConfigureAwait(false)).Pagination;

		public ValueTask DisposeAsync() => ReleaseAsync();

		/// <summary>The header, read once; a read cancelled by its caller's token is started again by the next caller.</summary>
		private async Task<Header> GetHeaderAsync(CancellationToken cancellationToken)
		{
			while (true)
			{
				Task<Header> header;
				lock (_gate)
				{
					if (_header is null || _header.IsCanceled)
					{
						// Once the stream is released, an unread header is an empty one.
						_header = Volatile.Read(ref _released) != 0
							? Task.FromResult(new Header(Pagination.Empty, null))
							: ReadHeaderAsync(cancellationToken);
					}

					header = _header;
				}

				try
				{
					return await header.WaitAsync(cancellationToken).ConfigureAwait(false);
				}
				catch (OperationCanceledException) when (header.IsCanceled && !cancellationToken.IsCancellationRequested)
				{
					// Another caller's token cancelled the read: this caller reads the header itself.
				}
			}
		}

		private async Task<Header> ReadHeaderAsync(CancellationToken cancellationToken)
		{
			_buffer ??= ArrayPool<byte>.Shared.Rent(InitialHeaderBufferSize);
			while (true)
			{
				if (_length == _buffer.Length)
				{
					byte[] larger = ArrayPool<byte>.Shared.Rent(_buffer.Length * 2);
					_buffer.AsSpan(0, _length).CopyTo(larger);
					ArrayPool<byte>.Shared.Return(_buffer);
					_buffer = larger;
				}

				int read = await utf8Json.ReadAsync(_buffer.AsMemory(_length), cancellationToken).ConfigureAwait(false);
				_length += read;

				if (TryParseHeader(_buffer.AsSpan(0, _length), isFinalBlock: read == 0, topLevelValues,
					out Pagination pagination, out int itemsStart, out bool itemsCloseTheRoot))
				{
					return new Header(pagination,
						itemsStart < 0 ? null : new ItemsArrayStream(this, itemsStart, itemsCloseTheRoot));
				}
			}
		}

		/// <summary>Copies the bytes read with the header that follow <paramref name="offset"/>; -1 once there are none.</summary>
		private int CopyBufferedBytes(ref int offset, Span<byte> destination)
		{
			byte[]? buffer = Volatile.Read(ref _buffer);
			if (buffer is null || offset >= _length)
			{
				ReturnBuffer();
				return -1;
			}

			int count = Math.Min(destination.Length, _length - offset);
			buffer.AsSpan(offset, count).CopyTo(destination);
			offset += count;
			return count;
		}

		private void ReturnBuffer()
		{
			if (Interlocked.Exchange(ref _buffer, null) is { } buffer)
			{
				ArrayPool<byte>.Shared.Return(buffer);
			}
		}

		private ValueTask ReleaseAsync()
		{
			if (Interlocked.Exchange(ref _released, 1) != 0)
			{
				return default;
			}

			ReturnBuffer();
			return utf8Json.DisposeAsync();
		}

		private readonly record struct Header(Pagination Pagination, Stream? Items);

		/// <summary>
		/// The items of one enumeration: each item is the call of System.Text.Json's enumerator, without a state
		/// machine when it completes synchronously.
		/// </summary>
		private sealed class ItemsEnumerator(PagedJsonReader<TValue> reader, CancellationToken cancellationToken)
			: IAsyncEnumerator<TValue?>
		{
			private IAsyncEnumerator<TValue?>? _items;
			private CancellationTokenSource? _linked;
			private bool _ended;

			public TValue? Current => _items is null ? default : _items.Current;

			[Diagnostics.CodeAnalysis.SuppressMessage(
				"Reliability",
				"CA2012:Use ValueTasks correctly",
				Justification = "Consumed once: read synchronously when complete, otherwise awaited once.")]
			public ValueTask<bool> MoveNextAsync()
			{
				if (_items is null || _ended)
				{
					return _ended ? new ValueTask<bool>(false) : StartAsync();
				}

				ValueTask<bool> next = _items.MoveNextAsync();
				if (next.IsCompletedSuccessfully)
				{
					return next.Result ? new ValueTask<bool>(true) : EndAsync();
				}

				return AwaitNextAsync(next);
			}

			public async ValueTask DisposeAsync()
			{
				_ended = true;
				try
				{
					if (_items is not null)
					{
						await _items.DisposeAsync().ConfigureAwait(false);
					}
				}
				finally
				{
					_linked?.Dispose();
					await reader.ReleaseAsync().ConfigureAwait(false);
				}
			}

			private async ValueTask<bool> StartAsync()
			{
				_ended = true;

				// One enumeration reads the items; a later one reports their failure, or has none left to read.
				if (Interlocked.Exchange(ref reader._enumerated, 1) != 0)
				{
					if (Volatile.Read(ref reader._failure) is { } failure)
					{
						ExceptionDispatchInfo.Throw(failure);
					}

					return false;
				}

				CancellationToken token = cancellationToken;
				if (reader.CreationToken.CanBeCanceled)
				{
					if (token.CanBeCanceled)
					{
						_linked = CancellationTokenSource.CreateLinkedTokenSource(reader.CreationToken, token);
						token = _linked.Token;
					}
					else
					{
						token = reader.CreationToken;
					}
				}

				try
				{
					Header header = await reader.GetHeaderAsync(token).ConfigureAwait(false);
					if (header.Items is null)
					{
						await reader.ReleaseAsync().ConfigureAwait(false);
						return false;
					}

					_items = JsonSerializer.DeserializeAsyncEnumerable(header.Items, reader.TypeInfo, token)
						.GetAsyncEnumerator(token);
				}
				catch (Exception exception) when (exception is not OperationCanceledException)
				{
					await FailAsync(exception).ConfigureAwait(false);
					throw;
				}

				_ended = false;
				return await AwaitNextAsync(_items.MoveNextAsync()).ConfigureAwait(false);
			}

			private async ValueTask<bool> AwaitNextAsync(ValueTask<bool> next)
			{
				try
				{
					if (await next.ConfigureAwait(false))
					{
						return true;
					}
				}
				catch (Exception exception) when (exception is not OperationCanceledException)
				{
					await FailAsync(exception).ConfigureAwait(false);
					throw;
				}

				return await EndAsync().ConfigureAwait(false);
			}

			private async ValueTask<bool> EndAsync()
			{
				_ended = true;
				await reader.ReleaseAsync().ConfigureAwait(false);
				return false;
			}

			private ValueTask FailAsync(Exception exception)
			{
				_ended = true;
				_ = Interlocked.CompareExchange(ref reader._failure, exception, null);
				return reader.ReleaseAsync();
			}
		}

		private JsonTypeInfo<TValue> TypeInfo => jsonTypeInfo;

		private CancellationToken CreationToken => creationToken;

		private Stream Source => utf8Json;

		/// <summary>
		/// The body from the items array on: the bytes read with the header, then the rest of the stream. When the
		/// items close the root object, its closing brace is left out, since System.Text.Json reads a root array and
		/// refuses anything after it: the last <c>}</c> of each read is held back and released when more JSON follows,
		/// and the one held at the end is the root object's.
		/// </summary>
		private sealed class ItemsArrayStream(PagedJsonReader<TValue> reader, int start, bool closesTheRoot) : Stream
		{
			private int _offset = start;
			private bool _holdsBrace;
			private bool _ended;
			private byte[]? _spill;
			private int _spillStart;
			private int _spillEnd;

			public override bool CanRead => true;

			public override bool CanSeek => false;

			public override bool CanWrite => false;

			public override long Length => throw new NotSupportedException();

			public override long Position
			{
				get => throw new NotSupportedException();
				set => throw new NotSupportedException();
			}

			public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
			{
				if (buffer.IsEmpty)
				{
					return 0;
				}

				if (_spillStart < _spillEnd)
				{
					return Drain(buffer.Span);
				}

				if (!closesTheRoot)
				{
					return await ReadSourceAsync(buffer, cancellationToken).ConfigureAwait(false);
				}

				// A held brace needs a byte of its own next to the new data: a one-byte read goes through a spill.
				if (buffer.Length < 2)
				{
					_spill ??= new byte[64];
					_spillStart = 0;
					_spillEnd = await FillAsync(_spill, cancellationToken).ConfigureAwait(false);
					return Drain(buffer.Span);
				}

				return await FillAsync(buffer, cancellationToken).ConfigureAwait(false);
			}

			public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

			public override void Flush()
			{
			}

			public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

			public override void SetLength(long value) => throw new NotSupportedException();

			public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

			/// <summary>Reads into <paramref name="buffer"/> (two bytes at least) the JSON before the last held brace.</summary>
			private async ValueTask<int> FillAsync(Memory<byte> buffer, CancellationToken cancellationToken)
			{
				while (!_ended)
				{
					int reserved = _holdsBrace ? 1 : 0;
					int read = await ReadSourceAsync(buffer[reserved..], cancellationToken).ConfigureAwait(false);
					if (read == 0)
					{
						_ended = true;
						if (!_holdsBrace)
						{
							throw new JsonException("A paged JSON body must end with the closing brace of its object.");
						}

						break;
					}

					Span<byte> data = buffer.Span.Slice(reserved, read);
					int last = data.LastIndexOfAnyExcept(" \t\r\n"u8);
					if (last < 0)
					{
						continue;
					}

					if (_holdsBrace)
					{
						buffer.Span[0] = (byte)'}';
					}

					_holdsBrace = data[last] == (byte)'}';
					int length = reserved + (_holdsBrace ? last : read);
					if (length > 0)
					{
						return length;
					}
				}

				return 0;
			}

			private ValueTask<int> ReadSourceAsync(Memory<byte> buffer, CancellationToken cancellationToken)
			{
				int copied = reader.CopyBufferedBytes(ref _offset, buffer.Span);
				return copied >= 0 ? new ValueTask<int>(copied) : reader.Source.ReadAsync(buffer, cancellationToken);
			}

			private int Drain(Span<byte> destination)
			{
				int count = Math.Min(destination.Length, _spillEnd - _spillStart);
				_spill.AsSpan(_spillStart, count).CopyTo(destination);
				_spillStart += count;
				return count;
			}
		}
	}

	/// <summary>
	/// Reads the header of a paged body up to its items array; false when <paramref name="json"/> ends inside it and
	/// more data may follow.
	/// </summary>
	/// <param name="json">The bytes read so far, from the start of the body.</param>
	/// <param name="isFinalBlock">Whether the body ends with <paramref name="json"/>.</param>
	/// <param name="topLevelValues">Whether a root array is read as the items.</param>
	/// <param name="pagination">The pagination of the body; <see cref="Pagination.Empty"/> when it has none.</param>
	/// <param name="itemsStart">The offset of the items array's opening bracket; -1 when the body has no items.</param>
	/// <param name="itemsCloseTheRoot">Whether the root object's closing brace follows the items array.</param>
	private static bool TryParseHeader(ReadOnlySpan<byte> json, bool isFinalBlock, bool topLevelValues,
		out Pagination pagination, out int itemsStart, out bool itemsCloseTheRoot)
	{
		pagination = Pagination.Empty;
		itemsStart = -1;
		itemsCloseTheRoot = false;

		// An empty body is an empty page: no items, no pagination (a 200 with an empty chunked body).
		if (json.TrimStart(" \t\r\n"u8).IsEmpty)
		{
			return isFinalBlock;
		}

		var reader = new Utf8JsonReader(json, isFinalBlock,
			new JsonReaderState(new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip }));

		if (!reader.Read())
		{
			return false;
		}

		if (reader.TokenType == JsonTokenType.StartArray)
		{
			if (!topLevelValues)
			{
				throw new JsonException(
					"A paged JSON body must be an object with an \"items\" array (and an optional \"pagination\"); " +
					"its root is an array. Read a root array with topLevelValues: true.");
			}

			itemsStart = (int)reader.TokenStartIndex;
			return true;
		}

		if (reader.TokenType != JsonTokenType.StartObject)
		{
			throw new JsonException(
				$"A paged JSON body must be an object with an \"items\" array; its root is a {reader.TokenType} value.");
		}

		if (!reader.Read())
		{
			return false;
		}

		if (reader.TokenType == JsonTokenType.PropertyName && reader.ValueTextEquals(PaginationPropertyNameUtf8))
		{
			if (!reader.Read())
			{
				return false;
			}

			Utf8JsonReader end = reader;
			if (!end.TrySkip())
			{
				return false;
			}

			int start = (int)reader.TokenStartIndex;
			pagination = JsonSerializer.Deserialize(json[start..(int)end.BytesConsumed], PaginationJsonContext.Default.Pagination);
			reader = end;

			if (!reader.Read())
			{
				return false;
			}
		}

		if (reader.TokenType == JsonTokenType.EndObject)
		{
			return true;
		}

		if (reader.TokenType != JsonTokenType.PropertyName || !reader.ValueTextEquals(ItemsPropertyNameUtf8))
		{
			string found = reader.TokenType == JsonTokenType.PropertyName
				? $"the property '{reader.GetString()}'"
				: $"a {reader.TokenType} token";
			throw new JsonException(
				"A paged JSON body is {\"pagination\":{…},\"items\":[…]}: an optional \"pagination\" first, \"items\" " +
				$"last and nothing else; found {found}.");
		}

		if (!reader.Read())
		{
			return false;
		}

		if (reader.TokenType != JsonTokenType.StartArray)
		{
			throw new JsonException($"The \"items\" of a paged JSON body must be an array; found a {reader.TokenType} value.");
		}

		itemsStart = (int)reader.TokenStartIndex;
		itemsCloseTheRoot = true;
		return true;
	}

	private static ReadOnlySpan<byte> PaginationPropertyNameUtf8 => "pagination"u8;
	private static ReadOnlySpan<byte> ItemsPropertyNameUtf8 => "items"u8;
}
