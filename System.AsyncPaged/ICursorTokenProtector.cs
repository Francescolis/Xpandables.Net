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
using System.Security.Cryptography;

namespace System.Collections.Generic;

/// <summary>
/// Authenticates continuation tokens, so a client cannot present a position the server did not issue.
/// </summary>
/// <remarks>Tokens are unsigned when no protector is given. <see cref="HmacCursorTokenProtector"/> signs with a key the
/// application holds; Xpandables.AspNetCore.AsyncPaged registers one over ASP.NET Core Data Protection.</remarks>
public interface ICursorTokenProtector
{
	/// <summary>Protects the bytes of a token.</summary>
	/// <param name="token">The bytes <see cref="ContinuationToken.Format"/> writes.</param>
	/// <returns>The protected bytes.</returns>
	byte[] Protect(ReadOnlySpan<byte> token);

	/// <summary>Verifies and unwraps protected bytes.</summary>
	/// <param name="protectedToken">Bytes <see cref="Protect"/> returned.</param>
	/// <returns>The token's bytes, or <see langword="null"/> when they were not protected by this protector (altered,
	/// another key, or not protected at all).</returns>
	byte[]? Unprotect(ReadOnlySpan<byte> protectedToken);
}

/// <summary>
/// Signs continuation tokens with HMAC-SHA256: the protected token is the token followed by its 32-byte signature,
/// verified in constant time.
/// </summary>
public sealed class HmacCursorTokenProtector : ICursorTokenProtector
{
	/// <summary>The length of the signature, in bytes.</summary>
	public const int SignatureLength = 32;

	private readonly byte[] _key;

	/// <summary>Initializes a new instance with a signing key.</summary>
	/// <param name="key">The secret key, at least <see cref="SignatureLength"/> bytes; it is copied.</param>
	/// <exception cref="ArgumentException"><paramref name="key"/> is shorter than <see cref="SignatureLength"/> bytes.</exception>
	public HmacCursorTokenProtector(ReadOnlySpan<byte> key)
	{
		if (key.Length < SignatureLength)
		{
			throw new ArgumentException($"An HMAC-SHA256 key has at least {SignatureLength} bytes; this one has {key.Length}.", nameof(key));
		}

		_key = key.ToArray();
	}

	/// <inheritdoc/>
	public byte[] Protect(ReadOnlySpan<byte> token)
	{
		byte[] signed = new byte[token.Length + SignatureLength];
		token.CopyTo(signed);
		_ = HMACSHA256.HashData(_key, token, signed.AsSpan(token.Length));
		return signed;
	}

	/// <inheritdoc/>
	public byte[]? Unprotect(ReadOnlySpan<byte> protectedToken)
	{
		if (protectedToken.Length < SignatureLength)
		{
			return null;
		}

		ReadOnlySpan<byte> token = protectedToken[..^SignatureLength];
		Span<byte> expected = stackalloc byte[SignatureLength];
		_ = HMACSHA256.HashData(_key, token, expected);
		return CryptographicOperations.FixedTimeEquals(expected, protectedToken[^SignatureLength..]) ? token.ToArray() : null;
	}
}
