using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace System.Tests;

public sealed class TextCryptographyTests
{
	private const string Key = "a passphrase";

	[Theory]
	[InlineData("")]
	[InlineData("hello world")]
	[InlineData("The quick brown fox jumps over the lazy dog é€")]
	public void Encrypt_Decrypt_RoundTrips(string plainText)
	{
		EncryptedValue encrypted = TextCryptography.Encrypt(plainText, Key);

		Assert.Equal(plainText, TextCryptography.Decrypt(encrypted, Key));
	}

	[Fact] // a random nonce and salt: equal plain texts never give equal values
	public void Encrypt_SameInput_GivesDifferentValues()
	{
		EncryptedValue first = TextCryptography.Encrypt("data", Key);
		EncryptedValue second = TextCryptography.Encrypt("data", Key);

		Assert.NotEqual(first.Value, second.Value);
		Assert.NotEqual(first.Salt, second.Salt);
	}

	[Fact] // the key is the caller's: the encrypted value does not carry it
	public void EncryptedValue_DoesNotCarryTheKey()
	{
		EncryptedValue encrypted = TextCryptography.Encrypt("data", Key);

		Assert.Equal(["Salt", "Value"], typeof(EncryptedValue).GetProperties().Select(property => property.Name).Order(StringComparer.Ordinal));
		Assert.DoesNotContain(Key, encrypted.ToString(), StringComparison.Ordinal);
	}

	[Fact] // format 1: version byte, nonce (12 bytes), cipher text, tag (16 bytes); the key is PBKDF2-HMAC-SHA256, 600 000 iterations
	public void Encrypt_Layout_IsVersionedAesGcmWithAPbkdf2Key()
	{
		const string plainText = "hello world";
		EncryptedValue encrypted = TextCryptography.Encrypt(plainText, Key);

		byte[] blob = Convert.FromBase64String(encrypted.Value);
		byte[] key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(Key), Convert.FromBase64String(encrypted.Salt), 600_000, HashAlgorithmName.SHA256, 32);
		byte[] plain = new byte[blob.Length - 1 - 12 - 16];
		using var aes = new AesGcm(key, 16);
		aes.Decrypt(blob.AsSpan(1, 12), blob.AsSpan(13, plain.Length), blob.AsSpan(13 + plain.Length), plain);

		Assert.Equal(1, blob[0]);
		Assert.Equal(plainText, Encoding.UTF8.GetString(plain));
	}

	[Fact] // a lone surrogate is not text: refused instead of decrypting to U+FFFD
	public void Encrypt_InvalidText_ThrowsArgumentException() =>
		Assert.ThrowsAny<ArgumentException>(() => TextCryptography.Encrypt("a\uD800", Key));

	[Fact] // the first byte is the format version; another version does not decrypt
	public void Decrypt_UnknownFormatVersion_ThrowsCryptographicException()
	{
		EncryptedValue encrypted = TextCryptography.Encrypt("data", Key);
		byte[] blob = Convert.FromBase64String(encrypted.Value);
		blob[0] = 2;

		Assert.Throws<CryptographicException>(() => TextCryptography.Decrypt(encrypted with { Value = Convert.ToBase64String(blob) }, Key));
	}

	[Fact]
	public void Decrypt_WrongKey_ThrowsCryptographicException()
	{
		EncryptedValue encrypted = TextCryptography.Encrypt("data", Key);

		Assert.ThrowsAny<CryptographicException>(() => TextCryptography.Decrypt(encrypted, "another passphrase"));
	}

	[Fact] // the tag authenticates the value: one altered byte is detected
	public void Decrypt_AlteredValue_ThrowsCryptographicException()
	{
		EncryptedValue encrypted = TextCryptography.Encrypt("data", Key);
		byte[] blob = Convert.FromBase64String(encrypted.Value);
		blob[13] ^= 1;

		Assert.ThrowsAny<CryptographicException>(() => TextCryptography.Decrypt(encrypted with { Value = Convert.ToBase64String(blob) }, Key));
	}

	[Theory] // a value or a salt that cannot be what Encrypt wrote fails like a wrong key
	[InlineData("not base64!", null)]
	[InlineData("AAAA", null)]
	[InlineData(null, "not base64!")]
	public void Decrypt_MalformedInput_ThrowsCryptographicException(string? value, string? salt)
	{
		EncryptedValue encrypted = TextCryptography.Encrypt("data", Key);
		EncryptedValue malformed = encrypted with { Value = value ?? encrypted.Value, Salt = salt ?? encrypted.Salt };

		Assert.Throws<CryptographicException>(() => TextCryptography.Decrypt(malformed, Key));
	}

	[Fact]
	public void Decrypt_DefaultEncryptedValue_ThrowsArgumentException() =>
		Assert.Throws<ArgumentException>(() => TextCryptography.Decrypt(default, Key));

	[Fact]
	public void Arguments_AreValidated()
	{
		EncryptedValue encrypted = TextCryptography.Encrypt("data", Key);

		Assert.Throws<ArgumentNullException>(() => TextCryptography.Encrypt(null!, Key));
		Assert.Throws<ArgumentNullException>(() => TextCryptography.Encrypt("data", null!));
		Assert.Throws<ArgumentException>(() => TextCryptography.Encrypt("data", ""));
		Assert.Throws<ArgumentNullException>(() => TextCryptography.Decrypt(encrypted, null!));
		Assert.Throws<ArgumentException>(() => TextCryptography.Decrypt(encrypted, ""));
	}

	[Fact]
	public void HashPassword_VerifiesTheSamePasswordOnly()
	{
		string hash = TextCryptography.HashPassword("correct horse");

		Assert.True(TextCryptography.VerifyPassword("correct horse", hash));
		Assert.False(TextCryptography.VerifyPassword("correct horsf", hash));
		Assert.False(TextCryptography.VerifyPassword("", hash));
	}

	[Fact] // a random salt per hash: equal passwords never give equal hashes
	public void HashPassword_SamePassword_GivesDifferentHashes() =>
		Assert.NotEqual(TextCryptography.HashPassword("pw"), TextCryptography.HashPassword("pw"));

	[Fact] // "pbkdf2-sha256$<iterations>$<salt>$<hash>": the count is stored, so a hash keeps verifying when it changes
	public void VerifyPassword_ReadsTheIterationCountFromTheHash()
	{
		byte[] salt = RandomNumberGenerator.GetBytes(16);
		byte[] derived = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes("pw"), salt, 1_000, HashAlgorithmName.SHA256, 32);
		string hash = $"pbkdf2-sha256$1000${Convert.ToBase64String(salt)}${Convert.ToBase64String(derived)}";

		Assert.True(TextCryptography.VerifyPassword("pw", hash));
		Assert.StartsWith("pbkdf2-sha256$600000$", TextCryptography.HashPassword("pw"), StringComparison.Ordinal);
	}

	[Fact]
	public void HashPassword_WithAnIterationCount_StoresItAndVerifies()
	{
		string hash = TextCryptography.HashPassword("pw", 100_000);

		Assert.StartsWith("pbkdf2-sha256$100000$", hash, StringComparison.Ordinal);
		Assert.True(TextCryptography.VerifyPassword("pw", hash));
		Assert.Equal(600_000, TextCryptography.DefaultPasswordIterations);
	}

	[Theory] // a count VerifyPassword refuses would make the hash unverifiable
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(99_999)]
	[InlineData(-1)]
	[InlineData(10_000_001)]
	public void HashPassword_IterationCountOutOfRange_Throws(int iterations) =>
		Assert.Throws<ArgumentOutOfRangeException>(() => TextCryptography.HashPassword("pw", iterations));

	[Fact] // defect: an empty password was hashed
	public void HashPassword_EmptyPassword_Throws() =>
		Assert.Throws<ArgumentException>(() => TextCryptography.HashPassword(string.Empty));

	[Theory] // defect: a salt Encrypt cannot have written cost a 600 000-iteration derivation before failing
	[InlineData(0)]
	[InlineData(8)]
	[InlineData(32)]
	public void Decrypt_SaltOfAnotherLength_FailsBeforeTheKeyDerivation(int saltLength)
	{
		EncryptedValue encrypted = TextCryptography.Encrypt("data", Key);
		EncryptedValue altered = encrypted with { Salt = Convert.ToBase64String(new byte[saltLength]) };

		// A valid Decrypt costs one key derivation: a yardstick that scales with the machine's load. The first call
		// warms up the JIT and the crypto provider; the yardstick is the faster of the next two.
		Assert.Equal("data", TextCryptography.Decrypt(encrypted, Key));
		var watch = Stopwatch.StartNew();
		Assert.Equal("data", TextCryptography.Decrypt(encrypted, Key));
		TimeSpan oneDerivation = watch.Elapsed;
		watch.Restart();
		Assert.Equal("data", TextCryptography.Decrypt(encrypted, Key));
		oneDerivation = TimeSpan.FromTicks(Math.Min(oneDerivation.Ticks, watch.Elapsed.Ticks));

		watch.Restart();
		for (int round = 0; round < 10; round++)
		{
			Assert.Throws<CryptographicException>(() => TextCryptography.Decrypt(altered, Key));
		}

		// Ten derivations would cost ten times the yardstick; ten length checks cost far less than one derivation.
		Assert.True(watch.Elapsed < oneDerivation, $"{watch.Elapsed} >= {oneDerivation}");
	}

	[Theory]
	[InlineData("")]
	[InlineData("plain text")]
	[InlineData("md5$1$AAAA$AAAA")]
	[InlineData("pbkdf2-sha256$0$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
	[InlineData("pbkdf2-sha256$x$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
	[InlineData("pbkdf2-sha256$1000$not base64$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
	[InlineData("pbkdf2-sha256$10000001$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
	[InlineData("pbkdf2-sha256$0600000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
	[InlineData("pbkdf2-sha256$1000$$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
	[InlineData("pbkdf2-sha256$1000$AAAAAAAAAAA=$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
	[InlineData("pbkdf2-sha256$1000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAA")]
	[InlineData("pbkdf2-sha256$1000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
	public void VerifyPassword_NotAHash_ThrowsFormatException(string hash) =>
		Assert.Throws<FormatException>(() => TextCryptography.VerifyPassword("pw", hash));

	[Fact]
	public void PasswordArguments_AreValidated()
	{
		Assert.Throws<ArgumentNullException>(() => TextCryptography.HashPassword(null!));
		Assert.Throws<ArgumentNullException>(() => TextCryptography.VerifyPassword(null!, "x"));
		Assert.Throws<ArgumentNullException>(() => TextCryptography.VerifyPassword("pw", null!));
	}

	[Fact]
	public void GenerateSalt_DefaultLength_Is32Base64Bytes() =>
		Assert.Equal(32, Convert.FromBase64String(TextCryptography.GenerateSalt()).Length);

	[Fact]
	public void GenerateSalt_SpecificLength_ReturnsThatManyBytes() =>
		Assert.Equal(16, Convert.FromBase64String(TextCryptography.GenerateSalt(16)).Length);

	[Theory]
	[InlineData(0)]
	[InlineData(-1)]
	[InlineData(65536)]
	public void GenerateSalt_LengthOutOfRange_Throws(int length) =>
		Assert.Throws<ArgumentOutOfRangeException>(() => TextCryptography.GenerateSalt(length));

	[Fact]
	public void GenerateSalt_ProducesDifferentSaltsEachCall() =>
		Assert.NotEqual(TextCryptography.GenerateSalt(), TextCryptography.GenerateSalt());
}
