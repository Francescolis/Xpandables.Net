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

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Text.Json;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// The buffer a <see cref="Utf8JsonWriter"/> writes to: a pooled array until <see cref="Forward"/>, the pipe after it.
/// </summary>
/// <remarks>
/// A <see cref="Utf8JsonWriter"/> over a <see cref="PipeWriter"/> advances the pipe by itself, in segments, before any
/// flush: bytes advanced cannot be taken back, so a failure before the first flush would leave part of a body in the
/// pipe (an HTTP response then sends it under a 500, or a problem appended to it). Holding the output here until the
/// first flush keeps the pipe untouched on such a failure. The writer is never reset (<see cref="Utf8JsonWriter.Reset()"/>
/// would forget its depth and its pending comma): only its target changes, between a flush of the writer and its next
/// write, when it holds no memory of this buffer.
/// </remarks>
internal sealed class DeferredPipeWriter(PipeWriter pipeWriter) : IBufferWriter<byte>, IDisposable
{
	private const int MinimumBufferSize = 4_096;

	private readonly PipeWriter _pipeWriter = pipeWriter;
	private byte[]? _buffer;
	private int _written;

	/// <summary>Whether the writes go to the pipe.</summary>
	public bool IsForwarding { get; private set; }

	/// <inheritdoc/>
	public void Advance(int count)
	{
		if (IsForwarding)
		{
			_pipeWriter.Advance(count);
			return;
		}

		ArgumentOutOfRangeException.ThrowIfNegative(count);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(count, (_buffer?.Length ?? 0) - _written);
		_written += count;
	}

	/// <inheritdoc/>
	public Memory<byte> GetMemory(int sizeHint = 0) =>
		IsForwarding ? _pipeWriter.GetMemory(sizeHint) : Reserve(sizeHint).AsMemory(_written);

	/// <inheritdoc/>
	public Span<byte> GetSpan(int sizeHint = 0) =>
		IsForwarding ? _pipeWriter.GetSpan(sizeHint) : Reserve(sizeHint).AsSpan(_written);

	/// <summary>Writes the buffered bytes to the pipe and returns the buffer to the pool: every later write goes to the
	/// pipe. Called once the writer is flushed; a second call does nothing.</summary>
	public void Forward()
	{
		if (IsForwarding)
		{
			return;
		}

		if (_written > 0)
		{
			_pipeWriter.Write(_buffer.AsSpan(0, _written));
		}

		IsForwarding = true;
		Release();
	}

	/// <summary>Returns the buffer to the pool; the bytes not forwarded are dropped.</summary>
	public void Dispose() => Release();

	private byte[] Reserve(int sizeHint)
	{
		int needed = Math.Max(sizeHint, 1);
		if (_buffer is not null && _buffer.Length - _written >= needed)
		{
			return _buffer;
		}

		int length = (int)Math.Min(Math.Max((long)_written + needed, Math.Max((long)(_buffer?.Length ?? 0) * 2, MinimumBufferSize)), Array.MaxLength);
		byte[] grown = ArrayPool<byte>.Shared.Rent(length);
		if (_buffer is not null)
		{
			_buffer.AsSpan(0, _written).CopyTo(grown);
			ArrayPool<byte>.Shared.Return(_buffer);
		}

		_buffer = grown;
		return grown;
	}

	private void Release()
	{
		if (_buffer is { } buffer)
		{
			_buffer = null;
			_written = 0;
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}
}
