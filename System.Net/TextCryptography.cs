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
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace System;

/// <summary>
/// Represents a value encrypted by <see cref="TextCryptography.Encrypt(string, string)"/>: the cipher text and the salt
/// of its key derivation.
/// </summary>
/// <remarks>The key is not part of the value: keep it apart, and pass it to
/// <see cref="TextCryptography.Decrypt(EncryptedValue, string)"/>.</remarks>
[DebuggerDisplay("Value = {Value}, Salt = {Salt}")]
[StructLayout(LayoutKind.Auto)]
public readonly record struct EncryptedValue
{
	/// <summary>
	/// Gets the encrypted value, base64: the format version (one byte, 1), the nonce (12 bytes), the cipher text and the
	/// authentication tag (16 bytes).
	/// </summary>
	public required string Value { get; init; }

	/// <summary>
	/// Gets the salt of the key derivation, base64.
	/// </summary>
	public required string Salt { get; init; }
}

/// <summary>
/// Provides authenticated encryption of text with a passphrase, and password hashing.
/// </summary>
/// <remarks>
/// <para><see cref="Encrypt(string, string)"/> uses AES-256-GCM with a random nonce, under a key derived from the
/// passphrase by PBKDF2-HMAC-SHA256 (600 000 iterations) over a random salt: equal plain texts give different values,
/// and an altered value or a wrong passphrase is detected when decrypting. Each call derives the key again, so it costs
/// the 600 000 iterations (a fraction of a second): encrypt a few secrets, not every row of a table. The first byte of a
/// value is its format version, which fixes the algorithm and the iteration count it was written with. The platform
/// must support AES-GCM (<see cref="AesGcm.IsSupported"/>).</para>
/// <para><see cref="HashPassword(string, int)"/> stores a password as PBKDF2-HMAC-SHA256 (600 000 iterations, random salt);
/// <see cref="VerifyPassword(string, string)"/> compares in constant time. A password is hashed, never encrypted.
/// Encryption and hashing have their own iteration counts: the hash stores its count, the encrypted value its format
/// version.</para>
/// <para>All methods are static and thread-safe.</para>
/// </remarks>
public static class TextCryptography
{
	/// <summary>
	/// The PBKDF2-HMAC-SHA256 iteration count <see cref="HashPassword(string, int)"/> uses by default: the OWASP Password
	/// Storage Cheat Sheet recommendation.
	/// </summary>
	public const int DefaultPasswordIterations = 600_000;

	/// <summary>
	/// The lowest PBKDF2-HMAC-SHA256 iteration count <see cref="HashPassword(string, int)"/> accepts.
	/// </summary>
	public const int MinPasswordIterations = 100_000;

	// Fixed by format version 1: changing it makes every value written with version 1 undecryptable. A new count is a
	// new format version, which Decrypt must keep reading.
	private const int EncryptionIterations = 600_000;
	private const byte FormatVersion = 1;
	private const int VersionSize = 1;
	private const int KeySize = 32; // AES-256
	private const int NonceSize = 12;
	private const int TagSize = 16;
	private const int SaltSize = 16;
	private const int HashSize = 32;
	private const int MaxIterations = 10_000_000;
	private const int MinSaltSize = 16;
	private const string HashPrefix = "pbkdf2-sha256";

	// Throws on a lone surrogate instead of writing U+FFFD: what is decrypted is what was encrypted.
	private static readonly UTF8Encoding s_strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

	/// <summary>
	/// Encrypts the specified value with a key derived from the specified passphrase.
	/// </summary>
	/// <param name="value">The value to encrypt.</param>
	/// <param name="key">The passphrase. It is not stored in the result.</param>
	/// <returns>The encrypted value and the salt of the key derivation.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="value"/> or <paramref name="key"/> is
	/// <see langword="null"/>.</exception>
	/// <exception cref="ArgumentException"><paramref name="key"/> is empty, or <paramref name="value"/> is not valid text
	/// (a lone surrogate).</exception>
	/// <exception cref="PlatformNotSupportedException">The platform does not support AES-GCM.</exception>
	public static EncryptedValue Encrypt(string value, string key)
	{
		ArgumentNullException.ThrowIfNull(value);
		ArgumentException.ThrowIfNullOrEmpty(key);
		EnsureAesGcm();

		byte[] plain = s_strictUtf8.GetBytes(value);
		byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
		byte[] derived = DeriveKey(key, salt);
		try
		{
			byte[] blob = new byte[VersionSize + NonceSize + plain.Length + TagSize];
			blob[0] = FormatVersion;
			Span<byte> nonce = blob.AsSpan(VersionSize, NonceSize);
			RandomNumberGenerator.Fill(nonce);

			using var aes = new AesGcm(derived, TagSize);
			aes.Encrypt(
				nonce,
				plain,
				blob.AsSpan(VersionSize + NonceSize, plain.Length),
				blob.AsSpan(VersionSize + NonceSize + plain.Length));

			return new EncryptedValue { Value = Convert.ToBase64String(blob), Salt = Convert.ToBase64String(salt) };
		}
		finally
		{
			CryptographicOperations.ZeroMemory(derived);
			CryptographicOperations.ZeroMemory(plain);
		}
	}

	/// <summary>
	/// Decrypts a value encrypted by <see cref="Encrypt(string, string)"/> with the same passphrase.
	/// </summary>
	/// <param name="encrypted">The encrypted value.</param>
	/// <param name="key">The passphrase the value was encrypted with.</param>
	/// <returns>The decrypted value.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
	/// <exception cref="ArgumentException"><paramref name="key"/> is empty, or <paramref name="encrypted"/> is a default
	/// value (no cipher text or salt).</exception>
	/// <exception cref="CryptographicException">The value does not decrypt with this passphrase: the passphrase is wrong,
	/// or the value or its salt was altered or is not what <see cref="Encrypt(string, string)"/> wrote.</exception>
	/// <exception cref="PlatformNotSupportedException">The platform does not support AES-GCM.</exception>
	public static string Decrypt(EncryptedValue encrypted, string key)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		EnsureAesGcm();
		if (encrypted.Value is null || encrypted.Salt is null)
		{
			throw new ArgumentException("The encrypted value has no cipher text or salt.", nameof(encrypted));
		}

		byte[] blob;
		byte[] salt;
		try
		{
			blob = Convert.FromBase64String(encrypted.Value);
			salt = Convert.FromBase64String(encrypted.Salt);
		}
		catch (FormatException exception)
		{
			throw new CryptographicException(Undecryptable, exception);
		}

		// Checked before the key derivation (600 000 iterations): a value or salt Encrypt cannot have written fails at once.
		if (blob.Length < VersionSize + NonceSize + TagSize || blob[0] != FormatVersion || salt.Length != SaltSize)
		{
			throw new CryptographicException(Undecryptable);
		}

		byte[] derived = DeriveKey(key, salt);
		byte[] plain = new byte[blob.Length - VersionSize - NonceSize - TagSize];
		try
		{
			// A wrong passphrase or an altered value fails the tag check (AuthenticationTagMismatchException).
			using var aes = new AesGcm(derived, TagSize);
			aes.Decrypt(
				blob.AsSpan(VersionSize, NonceSize),
				blob.AsSpan(VersionSize + NonceSize, plain.Length),
				blob.AsSpan(VersionSize + NonceSize + plain.Length),
				plain);

			return s_strictUtf8.GetString(plain);
		}
		finally
		{
			CryptographicOperations.ZeroMemory(derived);
			CryptographicOperations.ZeroMemory(plain);
		}
	}

	/// <summary>
	/// Hashes the specified password for storage.
	/// </summary>
	/// <remarks>The hash stores the iteration count it was made with, so the count of new hashes can change and the hashes
	/// already stored keep verifying. Each verification costs as much as the hashing: a lower count serves a workload that
	/// hashes often, at the price of a cheaper brute force.</remarks>
	/// <param name="password">The password to hash. Cannot be empty.</param>
	/// <param name="iterations">The PBKDF2 iteration count, from 100 000 (<see cref="MinPasswordIterations"/>) to
	/// 10 000 000. Defaults to
	/// <see cref="DefaultPasswordIterations"/>.</param>
	/// <returns>The hash, <c>pbkdf2-sha256$&lt;iterations&gt;$&lt;salt&gt;$&lt;hash&gt;</c> (salt and hash in base64),
	/// to pass to <see cref="VerifyPassword(string, string)"/>.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="password"/> is <see langword="null"/>.</exception>
	/// <exception cref="ArgumentException"><paramref name="password"/> is empty.</exception>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="iterations"/> is below 100 000 or above
	/// 10 000 000.</exception>
	public static string HashPassword(string password, int iterations = DefaultPasswordIterations)
	{
		ArgumentException.ThrowIfNullOrEmpty(password);
		ArgumentOutOfRangeException.ThrowIfLessThan(iterations, MinPasswordIterations);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(iterations, MaxIterations);

		byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
		byte[] hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, HashSize);

		return string.Create(
			CultureInfo.InvariantCulture,
			$"{HashPrefix}${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}");
	}

	/// <summary>
	/// Determines whether the specified password matches a hash produced by <see cref="HashPassword(string, int)"/>.
	/// </summary>
	/// <remarks>The iteration count is read from the hash, so a hash keeps verifying when the count of new hashes
	/// changes. The comparison runs in constant time. The hash must come from trusted storage: its iteration count (up
	/// to 10 000 000) sets the cost of the call.</remarks>
	/// <param name="password">The password to check.</param>
	/// <param name="passwordHash">The stored hash.</param>
	/// <returns><see langword="true"/> if the password matches; otherwise, <see langword="false"/>.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="password"/> or <paramref name="passwordHash"/> is
	/// <see langword="null"/>.</exception>
	/// <exception cref="FormatException"><paramref name="passwordHash"/> is not a hash produced by
	/// <see cref="HashPassword(string, int)"/>.</exception>
	public static bool VerifyPassword(string password, string passwordHash)
	{
		ArgumentNullException.ThrowIfNull(password);
		ArgumentNullException.ThrowIfNull(passwordHash);

		string[] parts = passwordHash.Split('$');
		if (parts.Length != 4
			|| parts[0] != HashPrefix
			|| parts[1].StartsWith('0', StringComparison.Ordinal)
			|| !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int iterations)
			|| iterations is < 1 or > MaxIterations)
		{
			throw new FormatException(NotAHash);
		}

		byte[] salt;
		byte[] expected;
		try
		{
			salt = Convert.FromBase64String(parts[2]);
			expected = Convert.FromBase64String(parts[3]);
		}
		catch (FormatException exception)
		{
			throw new FormatException(NotAHash, exception);
		}

		if (salt.Length < MinSaltSize || expected.Length is < 16 or > 64)
		{
			throw new FormatException(NotAHash);
		}

		byte[] actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
		return CryptographicOperations.FixedTimeEquals(actual, expected);
	}

	/// <summary>
	/// Generates a cryptographic salt of the specified length.
	/// </summary>
	/// <param name="length">The length of the salt to generate.
	/// Must be between 1 and 65535.</param>
	/// <returns>A base64 encoded string representing the generated salt.</returns>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when the length is
	/// less than 1 or greater than 65535.</exception>
	public static string GenerateSalt(int length = 32)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(length, 1);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(length, ushort.MaxValue);

		return Convert.ToBase64String(RandomNumberGenerator.GetBytes(length));
	}

	private const string Undecryptable =
		"The value does not decrypt with this key: the key is wrong, or the value or its salt was altered.";

	private const string NotAHash = "The value is not a password hash produced by TextCryptography.HashPassword.";

	private static byte[] DeriveKey(string key, byte[] salt) =>
		Rfc2898DeriveBytes.Pbkdf2(key, salt, EncryptionIterations, HashAlgorithmName.SHA256, KeySize);

	// Before the key derivation: an unsupported platform fails at once, not after 600 000 iterations.
	private static void EnsureAesGcm()
	{
		if (!AesGcm.IsSupported)
		{
			throw new PlatformNotSupportedException("AES-GCM is not supported on this platform.");
		}
	}
}
