using System.Security.Cryptography;
using System.Text;

namespace Social.Api.Security;

/// <summary>Salted SHA-256 (<c>salt.hash</c>, base64): one hash per call, so sign-up and sign-in cost microseconds.</summary>
// ponytail: a single fast hash is brute-forceable from a stolen table; a key-stretching hash (PBKDF2, Argon2) if this
// ever stores real passwords.
public static class PasswordHasher
{
	public static string Hash(string password)
	{
		byte[] salt = RandomNumberGenerator.GetBytes(16);
		return $"{Convert.ToBase64String(salt)}.{Convert.ToBase64String(Digest(salt, password))}";
	}

	public static bool Verify(string password, string hash)
	{
		int dot = hash.IndexOf('.', StringComparison.Ordinal);
		Span<byte> salt = stackalloc byte[16];
		Span<byte> expected = stackalloc byte[SHA256.HashSizeInBytes];
		return dot > 0
			&& Convert.TryFromBase64String(hash[..dot], salt, out int saltLength) && saltLength == salt.Length
			&& Convert.TryFromBase64String(hash[(dot + 1)..], expected, out int hashLength) && hashLength == expected.Length
			&& CryptographicOperations.FixedTimeEquals(Digest(salt, password), expected);
	}

	private static byte[] Digest(ReadOnlySpan<byte> salt, string password) =>
		SHA256.HashData([.. salt, .. Encoding.UTF8.GetBytes(password)]);
}
