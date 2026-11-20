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
/// writes: an optional <c>pagination</c> first, then <c>items</c>; other root properties before the items are skipped
/// (or, with <c>topLevelValues</c>, a root array of items). The items are read as they are enumerated, in one pass, by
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
		/// Deserializes a UTF-8 JSON Lines stream (one JSON value per line, .NET 11
		/// <see cref="JsonSerializer.DeserializeAsyncEnumerable{TValue}(Stream, JsonTypeInfo{TValue}, bool, CancellationToken)"/>
		/// with top-level values) into an asynchronous paged enumerable whose pagination is <paramref name="pagination"/>.
		/// </summary>
		/// <remarks>JSON Lines carries no pagination: pass the one the response headers carry
		/// (<see cref="PagedJsonLines.ReadPagination"/>), <see cref="Pagination.Empty"/> when it is unknown. The items can be
		/// enumerated once. The returned enumerable owns the stream: it is closed when the enumeration of the items ends (at
		/// the end, on a failure, or when the enumerator is disposed early) or when the enumerable is disposed, whichever
		/// comes first.</remarks>
		/// <typeparam name="TValue">The type of the items.</typeparam>
		/// <param name="utf8JsonLines">The UTF-8 JSON Lines stream.</param>
		/// <param name="jsonTypeInfo">The metadata of the items.</param>
		/// <param name="pagination">The pagination of the sequence; <see langword="null"/> for <see cref="Pagination.Empty"/>.</param>
		/// <param name="strategy">The pagination strategy of the sequence.</param>
		/// <param name="cancellationToken">The token of the sequence's whole life.</param>
		/// <returns>The items, as they are read.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="utf8JsonLines"/> or <paramref name="jsonTypeInfo"/> is null.</exception>
		public static IAsyncPagedEnumerable<TValue?> DeserializeAsyncPagedLines<TValue>(
			Stream utf8JsonLines,
			JsonTypeInfo<TValue> jsonTypeInfo,
			Pagination? pagination = null,
			PaginationStrategy strategy = PaginationStrategy.Manual,
			CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(utf8JsonLines);
			ArgumentNullException.ThrowIfNull(jsonTypeInfo);

			return DeserializeAsyncPagedLinesCore(utf8JsonLines, jsonTypeInfo, pagination ?? Pagination.Empty, strategy, cancellationToken);
		}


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
		/// <param name="readerOptions">The limits of the reader; <see langword="null"/> for <see cref="PagedJsonReaderOptions.Default"/>.</param>
		/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous operation.</param>
		/// <returns>An asynchronous paged enumerable that yields deserialized objects of type TValue from the provided JSON
		/// data. If the input contains no data, the enumerable will be empty.</returns>
		/// <exception cref="ArgumentNullException">Thrown when <paramref name="utf8Json"/> or <paramref name="jsonTypeInfo"/> is null.</exception>
		/// <exception cref="OperationCanceledException">Thrown when the operation is canceled.</exception>
		public static IAsyncPagedEnumerable<TValue?> DeserializeAsyncPagedEnumerable<TValue>(
			Stream utf8Json,
			JsonTypeInfo<TValue> jsonTypeInfo,
			PaginationStrategy strategy = PaginationStrategy.Manual,
			PagedJsonReaderOptions? readerOptions = null,
			CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(utf8Json);
			ArgumentNullException.ThrowIfNull(jsonTypeInfo);

			return DeserializeAsyncPagedEnumerable(
				utf8Json: utf8Json, topLevelValues: false, jsonTypeInfo: jsonTypeInfo, strategy: strategy, readerOptions: readerOptions,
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
		/// <param name="readerOptions">The limits of the reader; <see langword="null"/> for <see cref="PagedJsonReaderOptions.Default"/>.</param>
		/// <returns>An asynchronous paged enumerable that yields deserialized TValue elements from the provided JSON stream.</returns>
		/// <exception cref="ArgumentNullException">Thrown when <paramref name="utf8Json"/> or <paramref name="jsonTypeInfo"/> is null.</exception>
		/// <exception cref="OperationCanceledException">Thrown when the operation is canceled.</exception>
		public static IAsyncPagedEnumerable<TValue?> DeserializeAsyncPagedEnumerable<TValue>(
			Stream utf8Json,
			bool topLevelValues,
			JsonTypeInfo<TValue> jsonTypeInfo,
			PaginationStrategy strategy = PaginationStrategy.Manual,
			PagedJsonReaderOptions? readerOptions = null,
			CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(utf8Json);
			ArgumentNullException.ThrowIfNull(jsonTypeInfo);

			return DeserializeAsyncPagedEnumerableCore(utf8Json, jsonTypeInfo, topLevelValues, strategy, readerOptions,
				cancellationToken);
		}


		/// <summary>
		/// Deserializes a UTF-8 encoded JSON pipe reader into an asynchronous paged enumerable of values.
		/// </summary>
		/// <remarks>The reader is borrowed: disposing the sequence leaves it open, and the caller completes it.</remarks>
		/// <typeparam name="TValue">The type of objects to deserialize from the JSON data.</typeparam>
		/// <param name="utf8Json">The pipe reader that provides the UTF-8 encoded JSON data to be deserialized.</param>
		/// <param name="jsonTypeInfo">Metadata used to control the deserialization of objects of type TValue.</param>
		/// <param name="strategy">The pagination strategy to use when deserializing the JSON data.</param>
		/// <param name="readerOptions">The limits of the reader; <see langword="null"/> for <see cref="PagedJsonReaderOptions.Default"/>.</param>
		/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous operation.</param>
		/// <returns>An asynchronous paged enumerable that yields deserialized objects of type TValue from the provided JSON
		/// data. If the input contains no data, the enumerable will be empty.</returns>
		/// <exception cref="ArgumentNullException">Thrown when <paramref name="utf8Json"/> or <paramref name="jsonTypeInfo"/> is null.</exception>
		/// <exception cref="OperationCanceledException">Thrown when the operation is canceled.</exception>
		public static IAsyncPagedEnumerable<TValue?> DeserializeAsyncPagedEnumerable<TValue>(
			PipeReader utf8Json,
			JsonTypeInfo<TValue> jsonTypeInfo,
			PaginationStrategy strategy = PaginationStrategy.Manual,
			PagedJsonReaderOptions? readerOptions = null,
			CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(utf8Json);
			ArgumentNullException.ThrowIfNull(jsonTypeInfo);

			return DeserializeAsyncPagedEnumerable(
				utf8Json: utf8Json, topLevelValues: false, jsonTypeInfo: jsonTypeInfo, strategy: strategy, readerOptions: readerOptions,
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
		/// <param name="readerOptions">The limits of the reader; <see langword="null"/> for <see cref="PagedJsonReaderOptions.Default"/>.</param>
		/// <returns>An asynchronous paged enumerable that yields deserialized TValue elements from the provided JSON stream.</returns>
		/// <exception cref="ArgumentNullException">Thrown when <paramref name="utf8Json"/> or <paramref name="jsonTypeInfo"/> is null.</exception>
		/// <exception cref="OperationCanceledException">Thrown when the operation is canceled.</exception>
		public static IAsyncPagedEnumerable<TValue?> DeserializeAsyncPagedEnumerable<TValue>(
			PipeReader utf8Json,
			bool topLevelValues,
			JsonTypeInfo<TValue> jsonTypeInfo,
			PaginationStrategy strategy = PaginationStrategy.Manual,
			PagedJsonReaderOptions? readerOptions = null,
			CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(utf8Json);
			ArgumentNullException.ThrowIfNull(jsonTypeInfo);

			// The reader is borrowed: the stream over it leaves it open, and the caller completes it.
			return DeserializeAsyncPagedEnumerableCore(utf8Json.AsStream(leaveOpen: true), jsonTypeInfo, topLevelValues,
				strategy, readerOptions, cancellationToken);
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
		PagedJsonReaderOptions? readerOptions,
		CancellationToken cancellationToken)
	{
		// The reader is the sequence's source and its owner: disposing the sequence releases the stream, whether
		// or not the items were enumerated.
		PagedJsonReader<TValue> reader = new(utf8Json, jsonTypeInfo, topLevelValues,
			(readerOptions ?? PagedJsonReaderOptions.Default).MaxHeaderBytes, cancellationToken);
		return new AsyncPagedEnumerable<TValue?>(reader, reader.ReadPaginationAsync, strategy, owner: reader);
	}

	[Diagnostics.CodeAnalysis.SuppressMessage(
		"Reliability",
		"CA2000:Dispose objects before losing scope",
		Justification = "Ownership passes to the returned sequence, whose disposal disposes the reader.")]
	private static AsyncPagedEnumerable<TValue?> DeserializeAsyncPagedLinesCore<TValue>(
		Stream utf8JsonLines,
		JsonTypeInfo<TValue> jsonTypeInfo,
		Pagination pagination,
		PaginationStrategy strategy,
		CancellationToken cancellationToken)
	{
		JsonLinesReader<TValue> reader = new(utf8JsonLines, jsonTypeInfo, cancellationToken);
		return new AsyncPagedEnumerable<TValue?>(reader, _ => ValueTask.FromResult(pagination), strategy, owner: reader);
	}

	/// <summary>Reads JSON Lines once, through the .NET 11 top-level values of
	/// <see cref="JsonSerializer.DeserializeAsyncEnumerable{TValue}(Stream, JsonTypeInfo{TValue}, bool, CancellationToken)"/>,
	/// and owns the stream: released when the enumeration ends or when the reader is disposed.</summary>
	private sealed class JsonLinesReader<TValue>(
		Stream utf8JsonLines,
		JsonTypeInfo<TValue> jsonTypeInfo,
		CancellationToken creationToken) : IAsyncEnumerable<TValue?>, IAsyncDisposable
	{
		private int _enumerated;
		private int _released;

		public async IAsyncEnumerator<TValue?> GetAsyncEnumerator(CancellationToken cancellationToken = default)
		{
			if (Interlocked.Exchange(ref _enumerated, 1) != 0)
			{
				throw new InvalidOperationException("The items of a JSON Lines stream can be enumerated once.");
			}

			ObjectDisposedException.ThrowIf(Volatile.Read(ref _released) != 0, this);

			using CancellationTokenSource? linked = cancellationToken.CanBeCanceled && creationToken.CanBeCanceled
				? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, creationToken)
				: null;
			CancellationToken token = linked?.Token ?? (cancellationToken.CanBeCanceled ? cancellationToken : creationToken);

			try
			{
				await foreach (TValue? item in JsonSerializer.DeserializeAsyncEnumerable(utf8JsonLines, jsonTypeInfo, topLevelValues: true, token).ConfigureAwait(false))
				{
					yield return item;
				}
			}
			finally
			{
				await DisposeAsync().ConfigureAwait(false);
			}
		}

		public ValueTask DisposeAsync() =>
			Interlocked.Exchange(ref _released, 1) == 0 ? utf8JsonLines.DisposeAsync() : ValueTask.CompletedTask;
	}

	private static ReadOnlySpan<byte> JsonWhitespace => " \t\r\n"u8;

	private static ReadOnlySpan<byte> Utf8ByteOrderMark => [0xEF, 0xBB, 0xBF];

	/// <summary>
	/// Reads a paged body, <c>{"pagination":{…},"items":[…]}</c>: the header up to the items array here, the items
	/// array by <see cref="JsonSerializer.DeserializeAsyncEnumerable{TValue}(Stream, JsonTypeInfo{TValue}, CancellationToken)"/>
	/// in one pass.
	/// </summary>
	/// <remarks>
	/// <para>The body has an optional <c>pagination</c> before the <c>items</c>; other root properties before the items are
	/// skipped. With <c>topLevelValues</c>, a root array is the items. The header is read once, under the
	/// reader's own lifetime (the creation token, cancelled when the stream is released), and never past the opening
	/// bracket of the items, so a pagination request does not consume them; each caller waits for it with its own
	/// token.</para>
	/// <para>The items can be enumerated once (the input is a stream): the enumeration that reads them owns the stream,
	/// and a failure of the items is kept and reported to a later enumeration. The stream is released when that
	/// enumeration ends (at the end, on a failure, or when its enumerator is disposed) or when the sequence is
	/// disposed, whichever comes first, once a header read in progress has ended.</para>
	/// </remarks>
	private sealed class PagedJsonReader<TValue>(
		Stream utf8Json,
		JsonTypeInfo<TValue> jsonTypeInfo,
		bool topLevelValues,
		int maxHeaderBytes,
		CancellationToken creationToken) : IAsyncEnumerable<TValue?>, IAsyncDisposable
	{
		private const int InitialHeaderBufferSize = 4096;

		private readonly Lock _gate = new();
		private TaskCompletionSource<Header>? _header;
		private CancellationTokenSource? _lifetime;
		private bool _released;
		private int _enumerated;
		private Exception? _failure;

		// The header read fills the buffer; once it has completed, only the items stream reads the bytes after the
		// header, and it is the one that returns the buffer to the pool.
		private byte[]? _buffer;
		private int _length;

		public IAsyncEnumerator<TValue?> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
			new ItemsEnumerator(this, cancellationToken);

		public async ValueTask<Pagination> ReadPaginationAsync(CancellationToken cancellationToken) =>
			(await GetHeaderAsync(cancellationToken).ConfigureAwait(false)).Pagination;

		public ValueTask DisposeAsync() => ReleaseAsync();

		private JsonTypeInfo<TValue> TypeInfo => jsonTypeInfo;

		private CancellationToken CreationToken => creationToken;

		private Stream Source => utf8Json;

		/// <summary>The header, read once; the caller's token stops its wait, never the read.</summary>
		private Task<Header> GetHeaderAsync(CancellationToken cancellationToken)
		{
			TaskCompletionSource<Header>? started = null;
			TaskCompletionSource<Header> header;
			lock (_gate)
			{
				if (_header is null)
				{
					if (_released)
					{
						return Task.FromException<Header>(new ObjectDisposedException(typeof(IAsyncPagedEnumerable<TValue>).FullName));
					}

					_lifetime = creationToken.CanBeCanceled
						? CancellationTokenSource.CreateLinkedTokenSource(creationToken)
						: new CancellationTokenSource();
					_header = started = new TaskCompletionSource<Header>(TaskCreationOptions.RunContinuationsAsynchronously);
				}

				header = _header;
			}

			// Started outside the lock: the read runs synchronously up to its first incomplete await.
			if (started is not null)
			{
				_ = ReadHeaderAsync(started, _lifetime!.Token);
			}

			return header.Task.WaitAsync(cancellationToken);
		}

		[Diagnostics.CodeAnalysis.SuppressMessage(
			"Design",
			"CA1031:Do not catch general exception types",
			Justification = "Every failure is handed to the header's waiters through the completion source.")]
		private async Task ReadHeaderAsync(TaskCompletionSource<Header> header, CancellationToken cancellationToken)
		{
			try
			{
				_ = header.TrySetResult(await ReadHeaderCoreAsync(cancellationToken).ConfigureAwait(false));
			}
			catch (Exception exception)
			{
				// The exception itself, cancellation included, so a waiter rethrows the instance the read raised.
				ReturnBuffer();
				_ = header.TrySetException(exception);
			}
		}

		private async Task<Header> ReadHeaderCoreAsync(CancellationToken cancellationToken)
		{
			// The parse resumes after the last complete token of the previous attempt: each byte is parsed once.
			HeaderParser parser = new(topLevelValues);
			_buffer = ArrayPool<byte>.Shared.Rent(InitialHeaderBufferSize);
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
				int previous = _length;
				_length += read;

				// The header can only end at the items' opening bracket, at the root object's closing brace, or with
				// the body: a read bringing none of them leaves the parse as it was.
				if (read != 0 && _buffer.AsSpan(previous, read).IndexOfAny("[}"u8) < 0)
				{
					ThrowIfTheHeaderIsLongerThan(_length - ByteOrderMarkLength(_buffer.AsSpan(0, _length)));
					continue;
				}

				bool parsed;
				try
				{
					parsed = parser.TryParse(_buffer.AsSpan(0, _length), isFinalBlock: read == 0);
				}
				catch (JsonException exception) when (exception.GetType() != typeof(JsonException))
				{
					// The reader's own exception type is internal: reported as a JsonException, as the serializer does.
					throw new JsonException(exception.Message, exception);
				}

				if (parsed)
				{
					int itemsStart = parser.ItemsStart;
					ThrowIfTheHeaderIsLongerThan((itemsStart >= 0 ? itemsStart : parser.BodyEnd) - ByteOrderMarkLength(_buffer.AsSpan(0, _length)));
					if (itemsStart >= 0)
					{
						return new Header(parser.Pagination, new ItemsArrayStream(this, itemsStart, parser.ItemsCloseTheRoot));
					}

					await EnsureTheBodyEndsAsync(parser.BodyEnd, read == 0, cancellationToken).ConfigureAwait(false);
					ReturnBuffer();
					return new Header(parser.Pagination, null);
				}

				if (read == 0)
				{
					throw new JsonException("Incomplete JSON data encountered while reading a paged body.");
				}

				// The header has not ended within the bytes read: it is at least that long.
				ThrowIfTheHeaderIsLongerThan(_length - ByteOrderMarkLength(_buffer.AsSpan(0, _length)));
			}
		}

		// headerLength: the header's length in bytes, or, while it has not ended, the least it can be.
		private void ThrowIfTheHeaderIsLongerThan(int headerLength)
		{
			if (headerLength > maxHeaderBytes)
			{
				throw new JsonException(
					$"The header of a paged JSON body (everything before the \"items\" array) is longer than {maxHeaderBytes} bytes " +
					"(PagedJsonReaderOptions.MaxHeaderBytes).");
			}
		}

		/// <summary>Reads what follows a body without items: whitespace only, up to the end of the stream.</summary>
		private async Task EnsureTheBodyEndsAsync(int bodyEnd, bool ended, CancellationToken cancellationToken)
		{
			byte[] buffer = _buffer!;
			if (buffer.AsSpan(bodyEnd, _length - bodyEnd).ContainsAnyExcept(JsonWhitespace))
			{
				throw ContentAfterTheBody();
			}

			while (!ended)
			{
				int read = await utf8Json.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
				ended = read == 0;
				if (buffer.AsSpan(0, read).ContainsAnyExcept(JsonWhitespace))
				{
					throw ContentAfterTheBody();
				}
			}
		}

		private static JsonException ContentAfterTheBody() =>
			new("A paged JSON body ends with the closing brace of its object; content follows it.");

		/// <summary>Copies the bytes read with the header from <paramref name="offset"/>; returns the buffer once all are copied.</summary>
		private int CopyBufferedBytes(ref int offset, Span<byte> destination, out bool exhausted)
		{
			int count = Math.Min(destination.Length, _length - offset);
			_buffer.AsSpan(offset, count).CopyTo(destination);
			offset += count;
			exhausted = offset == _length;
			if (exhausted)
			{
				ReturnBuffer();
			}

			return count;
		}

		private void ReturnBuffer()
		{
			if (_buffer is { } buffer)
			{
				_buffer = null;
				ArrayPool<byte>.Shared.Return(buffer);
			}
		}

		/// <summary>Releases the stream once, after a header read in progress has ended.</summary>
		private async ValueTask ReleaseAsync()
		{
			TaskCompletionSource<Header>? header;
			CancellationTokenSource? lifetime;
			lock (_gate)
			{
				if (_released)
				{
					return;
				}

				_released = true;
				header = _header;
				lifetime = _lifetime;
			}

			if (header is not null && !header.Task.IsCompleted)
			{
				await lifetime!.CancelAsync().ConfigureAwait(false);
				await ((Task)header.Task).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
			}

			lifetime?.Dispose();
			await utf8Json.DisposeAsync().ConfigureAwait(false);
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
			private bool _owns;
			private bool _ended;

			public TValue? Current => _items is null ? default : _items.Current;

			[Diagnostics.CodeAnalysis.SuppressMessage(
				"Reliability",
				"CA2012:Use ValueTasks correctly",
				Justification = "Consumed once: read synchronously when complete, otherwise awaited once.")]
			public ValueTask<bool> MoveNextAsync()
			{
				if (_ended)
				{
					return new ValueTask<bool>(false);
				}

				if (_items is null)
				{
					return StartAsync();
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
				if (!_owns)
				{
					DisposeLinked();
					return;
				}

				try
				{
					if (_items is not null)
					{
						await _items.DisposeAsync().ConfigureAwait(false);
					}
				}
				finally
				{
					DisposeLinked();
					await reader.ReleaseAsync().ConfigureAwait(false);
				}
			}

			[Diagnostics.CodeAnalysis.SuppressMessage(
				"Design",
				"CA1031:Do not catch general exception types",
				Justification = "Recorded for later enumerations, then rethrown.")]
			private async ValueTask<bool> StartAsync()
			{
				// One enumeration reads the items; a later one reports their failure, or has none left to read.
				if (Interlocked.Exchange(ref reader._enumerated, 1) != 0)
				{
					_ended = true;
					if (Volatile.Read(ref reader._failure) is { } failure)
					{
						ExceptionDispatchInfo.Throw(failure);
					}

					throw new InvalidOperationException(
						"The items of a paged JSON body are read once, and this sequence has been enumerated already. " +
						"Materialize it (MaterializeAsync) to enumerate it again.");
				}

				_owns = true;
				CancellationToken token = LinkTokens();
				Header header;
				try
				{
					header = await reader.GetHeaderAsync(token).ConfigureAwait(false);
				}
				catch (OperationCanceledException) when (token.IsCancellationRequested)
				{
					// Only the wait was cancelled: nothing was read for this enumeration, a later one reads the items.
					_owns = false;
					DisposeLinked();
					Volatile.Write(ref reader._enumerated, 0);
					throw;
				}
				catch (Exception exception)
				{
					await FailAsync(exception).ConfigureAwait(false);
					throw;
				}

				if (header.Items is null)
				{
					return await EndAsync().ConfigureAwait(false);
				}

				_items = JsonSerializer.DeserializeAsyncEnumerable(header.Items, reader.TypeInfo, token)
					.GetAsyncEnumerator(token);
				return await AwaitNextAsync(_items.MoveNextAsync()).ConfigureAwait(false);
			}

			[Diagnostics.CodeAnalysis.SuppressMessage(
				"Design",
				"CA1031:Do not catch general exception types",
				Justification = "Recorded for later enumerations, then rethrown.")]
			private async ValueTask<bool> AwaitNextAsync(ValueTask<bool> next)
			{
				try
				{
					if (await next.ConfigureAwait(false))
					{
						return true;
					}
				}
				catch (Exception exception)
				{
					// Once the items are being read, a cancellation also loses them: it is kept like any failure.
					await FailAsync(exception).ConfigureAwait(false);
					throw;
				}

				return await EndAsync().ConfigureAwait(false);
			}

			private async ValueTask<bool> EndAsync()
			{
				_ended = true;
				DisposeLinked();
				await reader.ReleaseAsync().ConfigureAwait(false);
				return false;
			}

			private ValueTask FailAsync(Exception exception)
			{
				_ended = true;
				_ = Interlocked.CompareExchange(ref reader._failure, exception, null);
				DisposeLinked();
				return reader.ReleaseAsync();
			}

			private CancellationToken LinkTokens()
			{
				if (!reader.CreationToken.CanBeCanceled)
				{
					return cancellationToken;
				}

				if (!cancellationToken.CanBeCanceled)
				{
					return reader.CreationToken;
				}

				_linked = CancellationTokenSource.CreateLinkedTokenSource(reader.CreationToken, cancellationToken);
				return _linked.Token;
			}

			private void DisposeLinked()
			{
				_linked?.Dispose();
				_linked = null;
			}
		}

		/// <summary>
		/// The body from the items array on: the bytes read with the header, then the rest of the stream. When the
		/// items close the root object, its closing brace is left out, since System.Text.Json reads a root array and
		/// refuses anything after it: a <c>}</c> that ends a read is held back with the whitespace after it until more
		/// JSON follows, and the one held at the end of the stream is the root object's.
		/// </summary>
		private sealed class ItemsArrayStream(PagedJsonReader<TValue> reader, int start, bool closesTheRoot) : Stream
		{
			private int _offset = start;
			private bool _buffered = true;
			private bool _ended;
			private byte[] _held = new byte[16];
			private int _heldLength;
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

				if (!closesTheRoot)
				{
					return await ReadSourceAsync(buffer, cancellationToken).ConfigureAwait(false);
				}

				while (true)
				{
					if (_spillStart < _spillEnd)
					{
						int count = Math.Min(buffer.Length, _spillEnd - _spillStart);
						_spill.AsSpan(_spillStart, count).CopyTo(buffer.Span);
						_spillStart += count;
						return count;
					}

					if (_ended)
					{
						return 0;
					}

					// The held bytes go first: a buffer that cannot also take new data is filled through the spill.
					if (buffer.Length > _heldLength)
					{
						int written = await FillAsync(buffer, cancellationToken).ConfigureAwait(false);
						if (written >= 0)
						{
							return written;
						}
					}
					else
					{
						if (_spill is null || _spill.Length <= _heldLength)
						{
							_spill = new byte[Math.Max(64, _heldLength * 2)];
						}

						int written = await FillAsync(_spill, cancellationToken).ConfigureAwait(false);
						if (written >= 0)
						{
							_spillStart = 0;
							_spillEnd = written;
						}
					}
				}
			}

			public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

			public override void Flush()
			{
			}

			public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

			public override void SetLength(long value) => throw new NotSupportedException();

			public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

			/// <summary>
			/// One read into <paramref name="target"/> (longer than the held bytes): writes the held bytes, then the new
			/// JSON up to a <c>}</c> that ends it; returns the count written, 0 at the end, -1 when nothing can be
			/// written yet.
			/// </summary>
			private async ValueTask<int> FillAsync(Memory<byte> target, CancellationToken cancellationToken)
			{
				int held = _heldLength;
				int read = await ReadSourceAsync(target[held..], cancellationToken).ConfigureAwait(false);
				if (read == 0)
				{
					_ended = true;
					return held > 0
						? 0
						: throw new JsonException("A paged JSON body must end with the closing brace of its object.");
				}

				Span<byte> data = target.Span.Slice(held, read);
				int last = data.LastIndexOfAnyExcept(JsonWhitespace);
				if (last < 0 && held > 0)
				{
					// Whitespace after a held brace: held with it, since that brace may still be the root object's.
					Hold(data, append: true);
					return -1;
				}

				_held.AsSpan(0, held).CopyTo(target.Span);
				if (last >= 0 && data[last] == (byte)'}')
				{
					Hold(data[last..], append: false);
					int written = held + last;
					return written > 0 ? written : -1;
				}

				_heldLength = 0;
				return held + read;
			}

			private void Hold(ReadOnlySpan<byte> bytes, bool append)
			{
				int start = append ? _heldLength : 0;
				if (_held.Length < start + bytes.Length)
				{
					Array.Resize(ref _held, Math.Max(_held.Length * 2, start + bytes.Length));
				}

				bytes.CopyTo(_held.AsSpan(start));
				_heldLength = start + bytes.Length;
			}

			private ValueTask<int> ReadSourceAsync(Memory<byte> buffer, CancellationToken cancellationToken)
			{
				if (!_buffered)
				{
					return reader.Source.ReadAsync(buffer, cancellationToken);
				}

				int copied = reader.CopyBufferedBytes(ref _offset, buffer.Span, out bool exhausted);
				_buffered = !exhausted;
				return new ValueTask<int>(copied);
			}
		}
	}

	/// <summary>
	/// Reads the header of a paged body up to its items array, resumably: the root properties before it are read
	/// (pagination) or skipped (any other). Each call reads the bytes after the last complete token of the previous one,
	/// with the reader state it left, so a header that arrives in many small reads is parsed once.
	/// </summary>
	private sealed class HeaderParser(bool topLevelValues)
	{
		private JsonReaderState _state;
		private Phase _phase;
		private int _origin = -1;
		private int _position;
		private int _valueStart;
		private bool _isPagination;
		private bool _paginationRead;

		private enum Phase
		{
			Root,
			PropertyName,
			PropertyValue,
			InPropertyValue,
			ItemsValue
		}

		/// <summary>Gets the pagination of the body; <see cref="Pagination.Empty"/> when it has none.</summary>
		public Pagination Pagination { get; private set; } = Pagination.Empty;

		/// <summary>Gets the offset of the items array's opening bracket; -1 when the body has no items.</summary>
		public int ItemsStart { get; private set; } = -1;

		/// <summary>Gets a value indicating whether the root object's closing brace follows the items array.</summary>
		public bool ItemsCloseTheRoot { get; private set; }

		/// <summary>Gets, when the body has no items, the offset that follows it.</summary>
		public int BodyEnd { get; private set; }

		/// <summary>Reads the header further; false when <paramref name="body"/> ends inside it and more data may follow.</summary>
		/// <param name="body">The bytes read so far, from the start of the body: the bytes of the previous call and the
		/// ones read since.</param>
		/// <param name="isFinalBlock">Whether the body ends with <paramref name="body"/>.</param>
		public bool TryParse(ReadOnlySpan<byte> body, bool isFinalBlock)
		{
			// A UTF-8 byte order mark is skipped, as System.Text.Json's stream readers do.
			if (_origin < 0)
			{
				if (!isFinalBlock && body.Length < Utf8ByteOrderMark.Length && Utf8ByteOrderMark.StartsWith(body))
				{
					return false;
				}

				_origin = _position = body.StartsWith(Utf8ByteOrderMark) ? Utf8ByteOrderMark.Length : 0;
			}

			// An empty body is an empty page: no items, no pagination (a 200 with an empty chunked body).
			if (_phase == Phase.Root && body[_position..].TrimStart(JsonWhitespace).IsEmpty)
			{
				BodyEnd = body.Length;
				return isFinalBlock;
			}

			// Comments are not part of the format: the reader's defaults reject them.
			int start = _position;
			var reader = new Utf8JsonReader(body[start..], isFinalBlock, _state);
			while (reader.Read())
			{
				if (Accept(ref reader, body, start))
				{
					return true;
				}
			}

			// The next call resumes after the last complete token.
			_state = reader.CurrentState;
			_position = start + (int)reader.BytesConsumed;
			return false;
		}

		// One token of the header; true when the header ends with it. start: the offset in the body the reader reads from.
		private bool Accept(ref Utf8JsonReader reader, ReadOnlySpan<byte> body, int start)
		{
			switch (_phase)
			{
				case Phase.Root when reader.TokenType == JsonTokenType.StartArray:
					if (!topLevelValues)
					{
						throw new JsonException(
							"A paged JSON body must be an object with an \"items\" array (and an optional \"pagination\"); " +
							"its root is an array. Read a root array with topLevelValues: true.");
					}

					ItemsStart = start + (int)reader.TokenStartIndex;
					return true;

				case Phase.Root:
					_phase = reader.TokenType == JsonTokenType.StartObject
						? Phase.PropertyName
						: throw new JsonException(
							$"A paged JSON body must be an object with an \"items\" array; its root is a {reader.TokenType} value.");
					return false;

				case Phase.PropertyName when reader.TokenType == JsonTokenType.EndObject:
					BodyEnd = start + (int)reader.BytesConsumed;
					return true;

				// A property of the root object: the items end the header; the pagination is read; any other is skipped.
				case Phase.PropertyName when NameIs(ref reader, ItemsPropertyNameUtf8, "items"):
					_phase = Phase.ItemsValue;
					return false;

				case Phase.PropertyName:
					_isPagination = NameIs(ref reader, PaginationPropertyNameUtf8, "pagination");
					if (_isPagination && _paginationRead)
					{
						throw new JsonException("A paged JSON body holds one \"pagination\"; this one holds two.");
					}

					_phase = Phase.PropertyValue;
					return false;

				case Phase.ItemsValue:
					if (reader.TokenType != JsonTokenType.StartArray)
					{
						throw new JsonException($"The \"items\" of a paged JSON body must be an array; found a {reader.TokenType} value.");
					}

					ItemsStart = start + (int)reader.TokenStartIndex;
					ItemsCloseTheRoot = true;
					return true;

				case Phase.PropertyValue:
					_valueStart = start + (int)reader.TokenStartIndex;
					if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
					{
						_phase = Phase.InPropertyValue;
						return false;
					}

					EndPropertyValue(body, start + (int)reader.BytesConsumed);
					return false;

				// Inside an object or array value: it ends with the closing token at the depth of the root's properties.
				default:
					if (reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray && reader.CurrentDepth == 1)
					{
						EndPropertyValue(body, start + (int)reader.BytesConsumed);
					}

					return false;
			}
		}

		private void EndPropertyValue(ReadOnlySpan<byte> body, int end)
		{
			if (_isPagination)
			{
				Pagination = PaginationJson.Read(body[_valueStart..end]);
				_paginationRead = true;
			}

			_phase = Phase.PropertyName;
		}
	}

	// The length of the UTF-8 byte order mark the body starts with; 0 when it has none.
	private static int ByteOrderMarkLength(ReadOnlySpan<byte> body) => body.StartsWith(Utf8ByteOrderMark) ? Utf8ByteOrderMark.Length : 0;

	// The name in any casing: the exact name first, then an ASCII case-insensitive comparison (an escaped name is unescaped).
	private static bool NameIs(ref Utf8JsonReader reader, ReadOnlySpan<byte> utf8Name, string name) =>
		reader.ValueTextEquals(utf8Name)
		|| (reader.ValueIsEscaped
			? string.Equals(reader.GetString(), name, StringComparison.OrdinalIgnoreCase)
			: Ascii.EqualsIgnoreCase(reader.ValueSpan, utf8Name));

	private static ReadOnlySpan<byte> PaginationPropertyNameUtf8 => "pagination"u8;
	private static ReadOnlySpan<byte> ItemsPropertyNameUtf8 => "items"u8;
}
