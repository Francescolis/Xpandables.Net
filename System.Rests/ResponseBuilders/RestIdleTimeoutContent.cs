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
using System.Net;
using System.Net.Http.Headers;

namespace System.Rests.ResponseBuilders;

/// <summary>A response body whose reads fail with a <see cref="TimeoutException"/> after waiting longer than the idle
/// timeout for data. It wraps a body the caller reads after the send returned: a stream, a binary download.</summary>
/// <remarks>The content headers are copied; disposing it disposes the content it wraps.</remarks>
internal sealed class RestIdleTimeoutContent : HttpContent
{
	private readonly HttpContent _inner;
	private readonly TimeSpan _idleTimeout;
	private readonly TimeProvider _timeProvider;

	internal RestIdleTimeoutContent(HttpContent inner, TimeSpan idleTimeout, TimeProvider timeProvider)
	{
		_inner = inner;
		_idleTimeout = idleTimeout;
		_timeProvider = timeProvider;
		foreach (KeyValuePair<string, HeaderStringValues> header in inner.Headers.NonValidated)
		{
			_ = Headers.TryAddWithoutValidation(header.Key, header.Value);
		}
	}

	/// <inheritdoc/>
	protected override async Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) =>
		new RestIdleTimeoutStream(
			await _inner.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), _idleTimeout, _timeProvider);

	/// <inheritdoc/>
	protected override Task<Stream> CreateContentReadStreamAsync() => CreateContentReadStreamAsync(CancellationToken.None);

	/// <inheritdoc/>
	protected override Stream CreateContentReadStream(CancellationToken cancellationToken) =>
		new RestIdleTimeoutStream(_inner.ReadAsStream(cancellationToken), _idleTimeout, _timeProvider);

	/// <inheritdoc/>
	protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
	{
		Stream body = await CreateContentReadStreamAsync(cancellationToken).ConfigureAwait(false);
		await using (body.ConfigureAwait(false))
		{
			await body.CopyToAsync(stream, cancellationToken).ConfigureAwait(false);
		}
	}

	/// <inheritdoc/>
	protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
		SerializeToStreamAsync(stream, context, CancellationToken.None);

	/// <inheritdoc/>
	protected override bool TryComputeLength(out long length)
	{
		// The Content-Length received, when there was one, is among the copied headers.
		length = 0;
		return false;
	}

	/// <inheritdoc/>
	protected override void Dispose(bool disposing)
	{
		if (disposing)
		{
			_inner.Dispose();
		}

		base.Dispose(disposing);
	}
}

/// <summary>A read-only, non-seekable stream whose reads fail with a <see cref="TimeoutException"/> when no data arrives
/// within the idle timeout. Each read restarts the wait.</summary>
/// <remarks>A read is cancelled when its wait elapses, which aborts the body it reads (an HTTP connection is closed, not
/// drained): any later failure of a read of that body is a <see cref="TimeoutException"/> too. A synchronous read goes
/// through the asynchronous one, the only read a token can end.</remarks>
internal sealed class RestIdleTimeoutStream : Stream
{
	private readonly Stream _inner;
	private readonly TimeSpan _idleTimeout;
	private readonly TimeProvider _timeProvider;

	// One timer for every read: armed for the read, disarmed after it. Replaced only once it was cancelled.
	private CancellationTokenSource _idle;
	private bool _timedOut;
	private bool _disposed;

	internal RestIdleTimeoutStream(Stream inner, TimeSpan idleTimeout, TimeProvider timeProvider)
	{
		_inner = inner;
		_idleTimeout = idleTimeout;
		_timeProvider = timeProvider;
		_idle = new CancellationTokenSource(Timeout.InfiniteTimeSpan, timeProvider);
	}

	/// <inheritdoc/>
	public override bool CanRead => _inner.CanRead;

	/// <inheritdoc/>
	public override bool CanSeek => false;

	/// <inheritdoc/>
	public override bool CanWrite => false;

	/// <inheritdoc/>
	public override long Length => throw new NotSupportedException();

	/// <inheritdoc/>
	public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

	/// <inheritdoc/>
	public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		ObjectDisposedException.ThrowIf(_disposed, this);
		CancellationTokenSource idle = Arm();
		try
		{
			// The caller's cancellation reaches the read through the same token.
			using CancellationTokenRegistration caller = cancellationToken.UnsafeRegister(
				static state => ((CancellationTokenSource)state!).Cancel(), idle);
			return await _inner.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
		}
		catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
		{
			throw new OperationCanceledException(exception.Message, exception, cancellationToken);
		}
		catch (Exception exception) when (!cancellationToken.IsCancellationRequested
			&& (idle.IsCancellationRequested || _timedOut)
			&& exception is OperationCanceledException or IOException or ObjectDisposedException)
		{
			_timedOut = true;
			throw new TimeoutException(
				$"No data was received for {_idleTimeout} while reading the response body.", exception);
		}
		finally
		{
			Disarm(idle);
		}
	}

	/// <inheritdoc/>
	public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
		ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

	/// <inheritdoc/>
	public override int Read(byte[] buffer, int offset, int count) =>
		// A synchronous read takes no token: ending it by disposing the body would drain an HTTP/1.1 connection under the
		// blocked read. The asynchronous read is cancelled instead, which closes the connection.
		ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

	/// <inheritdoc/>
	public override int Read(Span<byte> buffer)
	{
		byte[] rented = ArrayPool<byte>.Shared.Rent(buffer.Length);
		try
		{
			int read = Read(rented, 0, buffer.Length);
			rented.AsSpan(0, read).CopyTo(buffer);
			return read;
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(rented);
		}
	}

	/// <inheritdoc/>
	public override void Flush()
	{
	}

	/// <inheritdoc/>
	public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

	/// <inheritdoc/>
	public override void SetLength(long value) => throw new NotSupportedException();

	/// <inheritdoc/>
	public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

	/// <inheritdoc/>
	public override async ValueTask DisposeAsync()
	{
		if (!_disposed)
		{
			_disposed = true;
			_idle.Dispose();
			await _inner.DisposeAsync().ConfigureAwait(false);
		}

		// Dispose(true), which finds both disposed, and SuppressFinalize.
		await base.DisposeAsync().ConfigureAwait(false);
	}

	/// <inheritdoc/>
	protected override void Dispose(bool disposing)
	{
		if (disposing && !_disposed)
		{
			_disposed = true;
			_idle.Dispose();
			_inner.Dispose();
		}

		base.Dispose(disposing);
	}

	// Starts the wait of one read. A source cancelled by an earlier read (its wait elapsed, or its caller cancelled)
	// cannot be reused: it is replaced, so that a read after a cancelled one waits again.
	private CancellationTokenSource Arm()
	{
		if (!_idle.TryReset())
		{
			_idle.Dispose();
			_idle = new CancellationTokenSource(Timeout.InfiniteTimeSpan, _timeProvider);
		}

		_idle.CancelAfter(_idleTimeout);
		return _idle;
	}

	// Ends the wait of one read. The stream may have been disposed during the read: its exception is the one to see.
	private static void Disarm(CancellationTokenSource idle)
	{
		try
		{
			idle.CancelAfter(Timeout.InfiniteTimeSpan);
		}
		catch (ObjectDisposedException)
		{
		}
	}
}
