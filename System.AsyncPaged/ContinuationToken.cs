/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Buffers;
using System.Buffers.Text;
using System.Text;

namespace System.Collections.Generic;

/// <summary>
/// The position a continuation token resumes from.
/// </summary>
public enum ContinuationTokenKind
{
	/// <summary>No kind: the value of a default <see cref="ContinuationToken"/>. It is never written, and
	/// <see cref="ContinuationToken.Parse"/> refuses it.</summary>
	None = 0,

	/// <summary>An offset: the number of rows the next page skips.</summary>
	Offset = 1,

	/// <summary>A keyset cursor: the key, and the tie-breaker, of the last row of the page.</summary>
	Cursor = 2
}

/// <summary>
/// An opaque continuation token: the offset of the next page, or the cursor of the last row read.
/// </summary>
/// <remarks>
/// <para>The text is base64url, without padding, of <c>version | kind | payload</c>, protected by an
/// <see cref="ICursorTokenProtector"/> when one is given. The version is 1. An offset payload is the offset as an
/// unsigned LEB128 varint; a cursor payload is the count of its strings (1, the key, or 2, the key and the
/// tie-breaker) followed by each string as its UTF-8 byte length (varint) and bytes. The strings are invariant: the key
/// formatted by the cursor, never a value of the current culture.</para>
/// <para><see cref="Parse"/> reads exactly what <see cref="Format"/> writes; anything else is a
/// <see cref="CursorTokenException"/>.</para>
/// </remarks>
public readonly record struct ContinuationToken
{
	/// <summary>The largest token, in characters, that <see cref="Parse"/> reads.</summary>
	public const int MaxLength = 4096;

	private const byte Version = 1;

	private static readonly UTF8Encoding s_strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

	private ContinuationToken(ContinuationTokenKind kind, long offset, string? key, string? tieBreaker)
	{
		Kind = kind;
		Offset = offset;
		Key = key;
		TieBreaker = tieBreaker;
	}

	/// <summary>Gets the position the token resumes from.</summary>
	public ContinuationTokenKind Kind { get; }

	/// <summary>Gets the offset of the next page; 0 for a cursor token.</summary>
	public long Offset { get; }

	/// <summary>Gets the key of the last row read, formatted invariantly; <see langword="null"/> for an offset token.</summary>
	public string? Key { get; }

	/// <summary>Gets the tie-breaker of the last row read, formatted invariantly; <see langword="null"/> for an offset token
	/// or a cursor over a unique key.</summary>
	public string? TieBreaker { get; }

	/// <summary>Creates the token of the page that starts at <paramref name="offset"/>.</summary>
	/// <param name="offset">The number of rows the next page skips. Zero or greater.</param>
	/// <returns>An offset token.</returns>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="offset"/> is negative.</exception>
	public static ContinuationToken ForOffset(long offset)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(offset);
		return new(ContinuationTokenKind.Offset, offset, null, null);
	}

	/// <summary>Creates the token of the page that starts after the row whose cursor is <paramref name="key"/> and
	/// <paramref name="tieBreaker"/>.</summary>
	/// <param name="key">The key of the last row read, formatted invariantly.</param>
	/// <param name="tieBreaker">Its tie-breaker, formatted invariantly, or <see langword="null"/> for a unique key.</param>
	/// <returns>A cursor token.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
	/// <exception cref="ArgumentException"><paramref name="key"/> or <paramref name="tieBreaker"/> is not valid UTF-16
	/// (it holds a lone surrogate).</exception>
	public static ContinuationToken ForCursor(string key, string? tieBreaker = null)
	{
		ArgumentNullException.ThrowIfNull(key);
		if (!IsValidUtf16(key))
		{
			throw new ArgumentException("The key is not valid UTF-16.", nameof(key));
		}

		if (tieBreaker is not null && !IsValidUtf16(tieBreaker))
		{
			throw new ArgumentException("The tie-breaker is not valid UTF-16.", nameof(tieBreaker));
		}

		return new(ContinuationTokenKind.Cursor, 0, key, tieBreaker);
	}

	/// <summary>Writes the token as text.</summary>
	/// <param name="protector">Signs the token; <see langword="null"/> writes it unsigned.</param>
	/// <returns>The base64url text of the token.</returns>
	/// <exception cref="InvalidOperationException">The token is <see langword="default"/>: it has no position; or its text
	/// would be longer than <see cref="MaxLength"/> characters, which <see cref="Parse"/> would refuse.</exception>
	public string Format(ICursorTokenProtector? protector = null)
	{
		ArrayBufferWriter<byte> buffer = new(64);
		Span<byte> head = buffer.GetSpan(2);
		head[0] = Version;
		head[1] = (byte)Kind;
		buffer.Advance(2);

		switch (Kind)
		{
			case ContinuationTokenKind.Offset:
				WriteVarInt(buffer, (ulong)Offset);
				break;
			case ContinuationTokenKind.Cursor:
				WriteVarInt(buffer, TieBreaker is null ? 1UL : 2UL);
				WriteString(buffer, Key!);
				if (TieBreaker is not null)
				{
					WriteString(buffer, TieBreaker);
				}

				break;
			default:
				throw new InvalidOperationException("A default ContinuationToken has no position: create one with ForOffset or ForCursor.");
		}

		ReadOnlySpan<byte> token = buffer.WrittenSpan;
		byte[] bytes = protector is null ? token.ToArray() : protector.Protect(token);
		return Base64Url.GetEncodedLength(bytes.Length) > MaxLength
			? throw new InvalidOperationException($"The cursor is too long for a continuation token: a token has at most {MaxLength} characters.")
			: Base64Url.EncodeToString(bytes);
	}

	private static bool IsValidUtf16(string value)
	{
		for (int index = 0; index < value.Length;)
		{
			if (!Rune.TryGetRuneAt(value, index, out Rune rune))
			{
				return false;
			}

			index += rune.Utf16SequenceLength;
		}

		return true;
	}

	/// <summary>Reads a token written by <see cref="Format"/>.</summary>
	/// <param name="token">The text of the token.</param>
	/// <param name="protector">Verifies the token's signature; <see langword="null"/> reads an unsigned token.</param>
	/// <returns>The token.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="token"/> is null.</exception>
	/// <exception cref="CursorTokenException">The token is empty or longer than <see cref="MaxLength"/>, is not base64url,
	/// has another version or an unknown kind, is truncated or followed by other bytes, or its signature does not verify.</exception>
	public static ContinuationToken Parse(string token, ICursorTokenProtector? protector = null)
	{
		ArgumentNullException.ThrowIfNull(token);
		if (token.Length is 0 or > MaxLength)
		{
			throw new CursorTokenException($"A continuation token has 1 to {MaxLength} characters; this one has {token.Length}.");
		}

		byte[] raw;
		try
		{
			raw = Base64Url.DecodeFromChars(token);
		}
		catch (FormatException exception)
		{
			throw new CursorTokenException("The continuation token is not base64url.", exception);
		}

		byte[] bytes = protector is null
			? raw
			: protector.Unprotect(raw)
				?? throw new CursorTokenException("The continuation token's signature is not valid: the token was altered, or issued with another key.");

		return Read(bytes);
	}

	private static ContinuationToken Read(ReadOnlySpan<byte> bytes)
	{
		if (bytes.Length < 2)
		{
			throw Malformed("it is too short");
		}

		if (bytes[0] != Version)
		{
			throw new CursorTokenException($"The continuation token has version {bytes[0]}; this library reads version {Version}.");
		}

		ReadOnlySpan<byte> payload = bytes[2..];
		ContinuationToken token = (ContinuationTokenKind)bytes[1] switch
		{
			ContinuationTokenKind.Offset => ReadOffset(ref payload),
			ContinuationTokenKind.Cursor => ReadCursor(ref payload),
			_ => throw Malformed($"its kind {bytes[1]} is unknown")
		};

		return payload.IsEmpty ? token : throw Malformed("bytes follow its payload");
	}

	private static ContinuationToken ReadOffset(ref ReadOnlySpan<byte> payload)
	{
		ulong offset = ReadVarInt(ref payload);
		return offset > long.MaxValue ? throw Malformed("its offset is out of range") : ForOffset((long)offset);
	}

	private static ContinuationToken ReadCursor(ref ReadOnlySpan<byte> payload)
	{
		ulong count = ReadVarInt(ref payload);
		if (count is not (1 or 2))
		{
			throw Malformed("a cursor holds a key and at most a tie-breaker");
		}

		string key = ReadString(ref payload);
		return ForCursor(key, count == 2 ? ReadString(ref payload) : null);
	}

	private static void WriteVarInt(ArrayBufferWriter<byte> buffer, ulong value)
	{
		Span<byte> span = buffer.GetSpan(10);
		int written = 0;
		while (value >= 0x80)
		{
			span[written++] = (byte)((value & 0x7F) | 0x80);
			value >>= 7;
		}

		span[written++] = (byte)value;
		buffer.Advance(written);
	}

	private static ulong ReadVarInt(ref ReadOnlySpan<byte> payload)
	{
		ulong value = 0;
		for (int index = 0, shift = 0; index < payload.Length && shift < 64; index++, shift += 7)
		{
			byte current = payload[index];
			if ((index > 0 && current == 0) || (shift == 63 && current > 1))
			{
				throw Malformed("a length or an offset is not in its shortest form");
			}

			value |= (ulong)(current & 0x7F) << shift;
			if ((current & 0x80) == 0)
			{
				payload = payload[(index + 1)..];
				return value;
			}
		}

		throw Malformed("a length or an offset is truncated");
	}

	private static void WriteString(ArrayBufferWriter<byte> buffer, string value)
	{
		int length = s_strictUtf8.GetByteCount(value);
		WriteVarInt(buffer, (ulong)length);
		buffer.Advance(s_strictUtf8.GetBytes(value, buffer.GetSpan(length)));
	}

	private static string ReadString(ref ReadOnlySpan<byte> payload)
	{
		ulong length = ReadVarInt(ref payload);
		if (length > (ulong)payload.Length)
		{
			throw Malformed("a string is truncated");
		}

		string value;
		try
		{
			value = s_strictUtf8.GetString(payload[..(int)length]);
		}
		catch (DecoderFallbackException exception)
		{
			throw new CursorTokenException("The continuation token holds a string that is not UTF-8.", exception);
		}

		payload = payload[(int)length..];
		return value;
	}

	private static CursorTokenException Malformed(string reason) => new($"The continuation token is malformed: {reason}.");
}

/// <summary>
/// The exception thrown when a continuation token cannot be read: malformed, of another version, altered, signed with
/// another key, or issued for another cursor. The token comes from the client: Xpandables.AspNetCore.AsyncPaged answers it
/// with 400.
/// </summary>
public sealed class CursorTokenException : FormatException
{
	/// <summary>Initializes a new instance with a default message.</summary>
	public CursorTokenException()
		: base("The continuation token is not valid.")
	{
	}

	/// <summary>Initializes a new instance with a message.</summary>
	/// <param name="message">What is wrong with the token.</param>
	public CursorTokenException(string message)
		: base(message)
	{
	}

	/// <summary>Initializes a new instance with a message and the exception that revealed the problem.</summary>
	/// <param name="message">What is wrong with the token.</param>
	/// <param name="innerException">The exception that revealed it.</param>
	public CursorTokenException(string message, Exception innerException)
		: base(message, innerException)
	{
	}
}
