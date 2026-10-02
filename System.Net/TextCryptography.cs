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
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace System;

/// <summary>
/// Represents an encrypted value along with its associated key and salt used for encryption.
/// </summary>
/// <remarks>This record struct is designed to encapsulate the necessary components for handling encrypted data
/// securely. The Key, Value, and Salt properties are required for proper encryption and decryption processes.</remarks>
[DebuggerDisplay("Key = {Key}, Value = {Value}, Salt = {Salt}")]
[StructLayout(LayoutKind.Auto)]
public readonly record struct EncryptedValue
{
	/// <summary>
	/// Gets the key used for encryption.
	/// </summary>
	public required string Key { get; init; }
	/// <summary>
	/// Gets the encrypted value.
	/// </summary>
	public required string Value { get; init; }
	/// <summary>
	/// Gets the salt used for encryption.
	/// </summary>
	public required string Salt { get; init; }
}

/// <summary>
///	Provides methods for encrypting, decrypting, and securely comparing text values using cryptographic techniques.
/// </summary>
/// <remarks>The TextCryptography class offers functionality for generating cryptographic salts, encrypting and
/// decrypting text with optional keys and salts, and comparing encrypted values to plain text. It is designed to
/// facilitate secure handling of sensitive information, such as passwords or confidential data, by leveraging
/// industry-standard algorithms. All methods are static and thread-safe, making the class suitable for use in
/// multi-threaded applications.</remarks>
public static class TextCryptography
{
	// OWASP Password Storage Cheat Sheet recommendation for PBKDF2-HMAC-SHA256. Changing this value makes
	// every value encrypted with the previous count undecryptable.
	private const int Pbkdf2Iterations = 600_000;

	/// <summary>
	/// Encrypts the specified value using the provided key and salt.
	/// </summary>
	/// <param name="value">The value to encrypt.</param>
	/// <param name="key">The key to use for encryption. If null, a key 
	/// will be generated.</param>
	/// <param name="salt">The salt to use for encryption. If null, a salt 
	/// will be generated.</param>
	/// <returns>An <see cref="EncryptedValue"/> containing the encrypted 
	/// value, key, and salt.</returns>
	public static EncryptedValue Encrypt(string value, string? key = default, string? salt = default)
		=> EncryptInternal(value, key, salt);

	/// <summary>
	/// Decrypts the specified encrypted value.
	/// </summary>
	/// <param name="encrypted">The encrypted value to decrypt.</param>
	/// <returns>The decrypted string.</returns>
	/// <exception cref="InvalidOperationException">The key, value or salt is missing, or the value or the salt is
	/// not base64.</exception>
	/// <exception cref="CryptographicException">The key or the salt does not match the cipher text (the padding
	/// check fails); this exception is not wrapped.</exception>
	public static string Decrypt(EncryptedValue encrypted)
		=> DecryptInternal(encrypted.Value, encrypted.Key, encrypted.Salt);

	/// <summary>
	/// Compares an encrypted value with a plain text value to determine if 
	/// they are equal.
	/// </summary>
	/// <param name="encrypted">The encrypted value to compare.</param>
	/// <param name="value">The plain text value to compare.</param>
	/// <returns>True if the encrypted value matches the plain text value; 
	/// otherwise, false.</returns>
	public static bool AreEqual(EncryptedValue encrypted, string value)
	{
		ArgumentNullException.ThrowIfNull(value);

		// A default value (no key, salt or cipher text) matches nothing: without this, a random key would be derived
		// (600 000 PBKDF2 iterations) only to compare against nothing.
		if (encrypted.Key is null || encrypted.Salt is null || encrypted.Value is null)
		{
			return false;
		}

		// Key and salt are taken from 'encrypted', so only the cipher-text can differ; it is compared in
		// constant time so the comparison does not reveal how many leading characters match.
		EncryptedValue comp = Encrypt(value, encrypted.Key, encrypted.Salt);
		return CryptographicOperations.FixedTimeEquals(
			MemoryMarshal.AsBytes(comp.Value.AsSpan()),
			MemoryMarshal.AsBytes(encrypted.Value.AsSpan()));
	}

	/// <summary>
	/// Generates a cryptographic salt of the specified length.
	/// </summary>
	/// <param name="length">The length of the salt to generate. 
	/// Must be between 1 and 65535.</param>
	/// <returns>A base64 encoded string representing the generated salt.</returns>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when the length is 
	/// less than 1 or greater than 65535.</exception>
	/// <exception cref="InvalidOperationException">Thrown when the salt 
	/// generation fails due to a cryptographic error.</exception>
	public static string GenerateSalt(int length = 32)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(length, 1);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(length, ushort.MaxValue);

		try
		{
			byte[] salt = new byte[length];
			RandomNumberGenerator.Fill(salt);
			return Convert.ToBase64String(salt);
		}
		catch (CryptographicException exception)
		{
			throw new InvalidOperationException(
				$"{nameof(GenerateSalt)} : Generating salt for '{length}' " +
				$"characters failed. See inner exception.",
				exception);
		}
	}

	/// <summary>
	/// Encrypts the specified value using the provided key and salt.
	/// </summary>
	/// <param name="value">The plain-text value to encrypt.</param>
	/// <param name="key">The key to use for encryption. If null, a key will be generated.</param>
	/// <param name="salt">The salt to use for encryption. If null, a salt will be generated.</param>
	/// <returns>An <see cref="EncryptedValue"/> containing the encrypted value, key, and salt.</returns>
	internal static EncryptedValue EncryptInternal(string value, string? key, string? salt)
	{
		key ??= TextGenerator.Generate(12);
		salt ??= GenerateSalt();

		byte[]? derivedBytes = null;
		byte[]? keyBytes = null;
		try
		{
			derivedBytes = DeriveKeyAndIV(key, salt);
			using var aes = Aes.Create();
			keyBytes = derivedBytes[..AesKeyLength];
			aes.Key = keyBytes;

			byte[] cipherBytes = aes.EncryptCbc(
				Encoding.UTF8.GetBytes(value),
				derivedBytes.AsSpan(AesKeyLength),
				PaddingMode.PKCS7);

			return new EncryptedValue
			{
				Key = key,
				Value = Convert.ToBase64String(cipherBytes),
				Salt = salt
			};
		}
		catch (Exception exception) when (IsCryptographyFailure(exception))
		{
			throw new InvalidOperationException(
				"Cryptography failed. See inner exception.",
				exception);
		}
		finally
		{
			if (derivedBytes is not null)
			{
				CryptographicOperations.ZeroMemory(derivedBytes);
			}

			if (keyBytes is not null)
			{
				CryptographicOperations.ZeroMemory(keyBytes);
			}
		}
	}

	/// <summary>
	/// Decrypts the specified cipher-text value using the provided key and salt.
	/// </summary>
	/// <param name="value">The Base64-encoded cipher-text to decrypt.</param>
	/// <param name="key">The key used during encryption.</param>
	/// <param name="salt">The salt used during encryption.</param>
	/// <returns>The decrypted plain-text string.</returns>
	internal static string DecryptInternal(string value, string key, string salt)
	{
		byte[]? derivedBytes = null;
		byte[]? keyBytes = null;
		try
		{
			byte[] cipherBytes = Convert.FromBase64String(value);
			derivedBytes = DeriveKeyAndIV(key, salt);
			using var aes = Aes.Create();
			keyBytes = derivedBytes[..AesKeyLength];
			aes.Key = keyBytes;

			byte[] plainBytes = aes.DecryptCbc(
				cipherBytes,
				derivedBytes.AsSpan(AesKeyLength),
				PaddingMode.PKCS7);

			return Encoding.UTF8.GetString(plainBytes);
		}
		catch (Exception exception) when (IsCryptographyFailure(exception))
		{
			throw new InvalidOperationException(
				"Cryptography failed. See inner exception.",
				exception);
		}
		finally
		{
			if (derivedBytes is not null)
			{
				CryptographicOperations.ZeroMemory(derivedBytes);
			}

			if (keyBytes is not null)
			{
				CryptographicOperations.ZeroMemory(keyBytes);
			}
		}
	}

	private const int AesKeyLength = 32; // AES-256
	private const int AesIVLength = 16; // AES block size

	// PBKDF2-SHA256 over SHA256(key) and the salt yields the AES key followed by the CBC IV.
	private static byte[] DeriveKeyAndIV(string key, string salt) =>
		Rfc2898DeriveBytes.Pbkdf2(
			SHA256.HashData(Encoding.UTF8.GetBytes(key)),
			Convert.FromBase64String(salt),
			Pbkdf2Iterations,
			HashAlgorithmName.SHA256,
			AesKeyLength + AesIVLength);

	// ArgumentException covers malformed input, including EncoderFallbackException (it derives from
	// ArgumentException); FormatException covers Base64 decoding; ObjectDisposedException/NotSupportedException/
	// TargetInvocationException cover the cryptographic primitives.
	private static bool IsCryptographyFailure(Exception exception) =>
		exception is FormatException
			or ObjectDisposedException
			or ArgumentException
			or NotSupportedException
			or TargetInvocationException;
}
