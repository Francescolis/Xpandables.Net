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
/// The buffer a <see cref="Utf8JsonWriter"/> writes to: memory leased from the pipe, handed to the pipe
/// (<see cref="PipeWriter.Advance"/>) only by <see cref="Commit"/>, at a flush point.
/// </summary>
/// <remarks>
/// <para><c>JsonSerializer.Serialize(Utf8JsonWriter, …)</c> commits each item to its target: written straight into a
/// <see cref="PipeWriter"/>, a failure before the first flush leaves part of a body in the pipe (an HTTP response then sends
/// it under a 500, or a problem appended to it). Here the writer writes into memory leased from the pipe
/// (<see cref="PipeWriter.GetMemory"/>), and nothing is advanced before a flush point: a failure before the first one leaves
/// the pipe as it was, its lease simply never advanced. The bytes are written where the pipe will read them, without a copy,
/// and the pipe is called once per lease instead of twice per item.</para>
/// <para>A lease holds the first flush (16 KB and the item that crossed it). An item that does not fit what is left of it
/// before the first commit cannot be advanced: the bytes move to a pooled array, written to the pipe at the commit (the
/// copy System.Text.Json makes for a stream). After the first commit a full lease is advanced and another one taken. One
/// instance per thread is reused, as System.Text.Json reuses its writers: <see cref="Rent"/> takes it, <see cref="Return"/>
/// drops what was not committed and gives it back.</para>
/// </remarks>
internal sealed class DeferredPipeWriter : IBufferWriter<byte>
{
	// The first flush comes once 16 KB are written, after the item that crossed it: one lease of this size holds it.
	private const int LeaseSize = 20_480;

	[ThreadStatic]
	private static DeferredPipeWriter? t_cached;

	private PipeWriter? _pipeWriter;
	private Memory<byte> _lease;
	private byte[]? _overflow;
	private int _written;
	private bool _committed;

	private DeferredPipeWriter()
	{
	}

	/// <summary>A buffer in front of <paramref name="pipeWriter"/>: this thread's cached instance, or a new one.</summary>
	public static DeferredPipeWriter Rent(PipeWriter pipeWriter)
	{
		DeferredPipeWriter writer = t_cached ?? new DeferredPipeWriter();
		t_cached = null;
		writer._pipeWriter = pipeWriter;
		return writer;
	}

	/// <summary>Drops what was not committed (a lease is never advanced; the pooled array returns to the pool) and caches
	/// the instance for this thread.</summary>
	public static void Return(DeferredPipeWriter writer)
	{
		if (writer._overflow is { } overflow)
		{
			writer._overflow = null;
			ArrayPool<byte>.Shared.Return(overflow);
		}

		writer._lease = default;
		writer._written = 0;
		writer._committed = false;
		writer._pipeWriter = null;
		t_cached = writer;
	}

	/// <inheritdoc/>
	public void Advance(int count)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(count);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(count, (_overflow?.Length ?? _lease.Length) - _written);
		_written += count;
	}

	/// <inheritdoc/>
	public Memory<byte> GetMemory(int sizeHint = 0) => Reserve(Math.Max(sizeHint, 1));

	/// <inheritdoc/>
	public Span<byte> GetSpan(int sizeHint = 0) => Reserve(Math.Max(sizeHint, 1)).Span;

	/// <summary>Hands the bytes written to the pipe: the lease is advanced, or the pooled array written. Called at a flush
	/// point, once the writer is flushed.</summary>
	public void Commit()
	{
		if (_overflow is { } overflow)
		{
			_pipeWriter!.Write(overflow.AsSpan(0, _written));
			_overflow = null;
			ArrayPool<byte>.Shared.Return(overflow);
		}
		else if (_written > 0)
		{
			_pipeWriter!.Advance(_written);
		}

		_lease = default;
		_written = 0;
		_committed = true;
	}

	private Memory<byte> Reserve(int needed)
	{
		if (_overflow is not null)
		{
			if (_overflow.Length - _written < needed)
			{
				Grow(needed, _overflow.AsSpan(0, _written));
			}

			return _overflow.AsMemory(_written);
		}

		if (_lease.Length - _written >= needed)
		{
			return _lease[_written..];
		}

		if (_written == 0)
		{
			// A new lease: nothing written to the one before, if any.
			_lease = _pipeWriter!.GetMemory(Math.Max(needed, LeaseSize));
			return _lease;
		}

		if (_committed)
		{
			// After the first commit the response has its first part: a full lease is advanced, another one taken.
			_pipeWriter!.Advance(_written);
			_written = 0;
			_lease = _pipeWriter.GetMemory(Math.Max(needed, LeaseSize));
			return _lease;
		}

		// Before the first commit nothing may be advanced: the bytes move to a pooled array, written at the commit.
		Grow(needed, _lease.Span[.._written]);
		_lease = default;
		return _overflow!.AsMemory(_written);
	}

	private void Grow(int needed, ReadOnlySpan<byte> written)
	{
		long length = Math.Max((long)_written + needed, Math.Max((long)written.Length * 2, LeaseSize * 2L));
		byte[] grown = ArrayPool<byte>.Shared.Rent((int)Math.Min(length, Array.MaxLength));
		written.CopyTo(grown);
		if (_overflow is { } previous)
		{
			ArrayPool<byte>.Shared.Return(previous);
		}

		_overflow = grown;
	}
}
