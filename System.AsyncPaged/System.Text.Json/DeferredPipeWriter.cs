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
/// The buffer a <see cref="Utf8JsonWriter"/> writes to until the first flush: a pooled array, moved into the pipe by
/// <see cref="Forward"/>; after it, the writes go to the pipe.
/// </summary>
/// <remarks>
/// <para><c>JsonSerializer.Serialize(Utf8JsonWriter, …)</c> commits each item to its target: written straight into a
/// <see cref="PipeWriter"/>, a failure before the first flush leaves part of a body in the pipe (an HTTP response then sends
/// it under a 500, or a problem appended to it). Holding the output here until the first flush keeps the pipe untouched on
/// such a failure, as System.Text.Json's own <c>PooledByteBufferWriter</c> holds what it serializes to a stream until a
/// flush. The array is rented once, large enough for the first flush (16 KB and the item that crossed it).</para>
/// <para>After the first flush the serializer resets its writer onto the pipe (compact output) and stops using this
/// buffer; indented output keeps writing through it, forwarded to the pipe. One instance per thread is reused, as
/// System.Text.Json reuses its writers: <see cref="Rent"/> takes it, <see cref="Return"/> releases its array and gives it
/// back.</para>
/// </remarks>
internal sealed class DeferredPipeWriter : IBufferWriter<byte>
{
	// The first flush comes once 16 KB are written, after the item that crossed it: one rent of this size usually holds
	// everything written before it (ArrayPool rounds it up to 32 KB).
	private const int InitialBufferSize = 20_480;

	[ThreadStatic]
	private static DeferredPipeWriter? t_cached;

	private PipeWriter? _pipeWriter;
	private byte[]? _buffer;
	private int _written;

	private DeferredPipeWriter()
	{
	}

	/// <summary>Whether the writes go to the pipe.</summary>
	public bool IsForwarding { get; private set; }

	/// <summary>A buffer in front of <paramref name="pipeWriter"/>: this thread's cached instance, or a new one.</summary>
	public static DeferredPipeWriter Rent(PipeWriter pipeWriter)
	{
		DeferredPipeWriter writer = t_cached ?? new DeferredPipeWriter();
		t_cached = null;
		writer._pipeWriter = pipeWriter;
		return writer;
	}

	/// <summary>Returns the array to the pool (the bytes not forwarded are dropped) and caches the instance for this
	/// thread.</summary>
	public static void Return(DeferredPipeWriter writer)
	{
		writer.Release();
		writer._pipeWriter = null;
		writer.IsForwarding = false;
		t_cached = writer;
	}

	/// <inheritdoc/>
	public void Advance(int count)
	{
		if (IsForwarding)
		{
			_pipeWriter!.Advance(count);
			return;
		}

		ArgumentOutOfRangeException.ThrowIfNegative(count);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(count, (_buffer?.Length ?? 0) - _written);
		_written += count;
	}

	/// <inheritdoc/>
	public Memory<byte> GetMemory(int sizeHint = 0) =>
		IsForwarding ? _pipeWriter!.GetMemory(sizeHint) : Reserve(sizeHint).AsMemory(_written);

	/// <inheritdoc/>
	public Span<byte> GetSpan(int sizeHint = 0) =>
		IsForwarding ? _pipeWriter!.GetSpan(sizeHint) : Reserve(sizeHint).AsSpan(_written);

	/// <summary>Writes the buffered bytes to the pipe and returns the array to the pool: every later write goes to the
	/// pipe. Called once the writer is flushed; a second call does nothing.</summary>
	public void Forward()
	{
		if (IsForwarding)
		{
			return;
		}

		if (_written > 0)
		{
			_pipeWriter!.Write(_buffer.AsSpan(0, _written));
		}

		IsForwarding = true;
		Release();
	}

	private byte[] Reserve(int sizeHint)
	{
		int needed = Math.Max(sizeHint, 1);
		if (_buffer is not null && _buffer.Length - _written >= needed)
		{
			return _buffer;
		}

		// An item larger than what is left: double, keeping what is written.
		long length = Math.Max((long)_written + needed, Math.Max((long)(_buffer?.Length ?? 0) * 2, InitialBufferSize));
		byte[] grown = ArrayPool<byte>.Shared.Rent((int)Math.Min(length, Array.MaxLength));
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
			ArrayPool<byte>.Shared.Return(buffer);
		}

		_written = 0;
	}
}
