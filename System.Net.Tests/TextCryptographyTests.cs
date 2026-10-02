using System.Security.Cryptography;

namespace System.Tests;

public sealed class TextCryptographyTests
{
	[Fact]
	public void Encrypt_WithKeyAndSalt_ReturnsEncryptedValue()
	{
		EncryptedValue result = TextCryptography.Encrypt("hello world", "mykey", TextCryptography.GenerateSalt());

		Assert.NotNull(result.Key);
		Assert.NotNull(result.Value);
		Assert.NotNull(result.Salt);
		Assert.NotEqual("hello world", result.Value);
	}

	[Fact]
	public void Encrypt_WithDefaultKeyAndSalt_GeneratesKeyAndSalt()
	{
		EncryptedValue result = TextCryptography.Encrypt("test");

		Assert.NotNull(result.Key);
		Assert.NotNull(result.Salt);
		Assert.NotEmpty(result.Key);
		Assert.NotEmpty(result.Salt);
	}

	[Fact]
	public void Decrypt_Roundtrip_ReturnsOriginalValue()
	{
		const string original = "sensitive data";
		EncryptedValue encrypted = TextCryptography.Encrypt(original);

		var decrypted = TextCryptography.Decrypt(encrypted);

		Assert.Equal(original, decrypted);
	}

	[Fact]
	public void Decrypt_WithSpecificKeyAndSalt_Roundtrip_ReturnsOriginal()
	{
		const string original = "my secret message";
		var salt = TextCryptography.GenerateSalt();

		EncryptedValue encrypted = TextCryptography.Encrypt(original, "mykey", salt);
		var decrypted = TextCryptography.Decrypt(encrypted);

		Assert.Equal(original, decrypted);
	}

	[Fact]
	public void AreEqual_SameValue_ReturnsTrue()
	{
		const string value = "password123";
		EncryptedValue encrypted = TextCryptography.Encrypt(value);

		var result = TextCryptography.AreEqual(encrypted, value);

		Assert.True(result);
	}

	[Fact]
	public void AreEqual_DifferentValue_ReturnsFalse()
	{
		EncryptedValue encrypted = TextCryptography.Encrypt("original");

		var result = TextCryptography.AreEqual(encrypted, "different");

		Assert.False(result);
	}

	[Fact] // deferred minor N5: values of another length compare unequal
	public void AreEqual_ValueOfAnotherLength_ReturnsFalse()
	{
		EncryptedValue encrypted = TextCryptography.Encrypt("short");

		Assert.False(TextCryptography.AreEqual(encrypted, new string('x', 500)));
		Assert.False(TextCryptography.AreEqual(encrypted, string.Empty));
	}

	[Fact] // deferred minor N5: a default value (no key, salt or cipher text) matches nothing
	public void AreEqual_DefaultEncryptedValue_ReturnsFalse()
	{
		Assert.False(TextCryptography.AreEqual(default, "anything"));
		Assert.False(TextCryptography.AreEqual(default, string.Empty));
	}

	[Fact]
	public void AreEqual_NullValue_ThrowsArgumentNullException()
	{
		EncryptedValue encrypted = TextCryptography.Encrypt("test");

		Assert.Throws<ArgumentNullException>(() => TextCryptography.AreEqual(encrypted, null!));
	}

	[Fact]
	public void GenerateSalt_DefaultLength_ReturnsBase64String()
	{
		var salt = TextCryptography.GenerateSalt();

		Assert.NotNull(salt);
		Assert.NotEmpty(salt);
	}

	[Fact]
	public void GenerateSalt_SpecificLength_ReturnsBase64String()
	{
		var salt = TextCryptography.GenerateSalt(16);

		Assert.NotNull(salt);
		Assert.NotEmpty(salt);
	}

	[Fact]
	public void GenerateSalt_LengthZero_ThrowsArgumentOutOfRangeException()
	{
		Assert.Throws<ArgumentOutOfRangeException>(() => TextCryptography.GenerateSalt(0));
	}

	[Fact]
	public void GenerateSalt_NegativeLength_ThrowsArgumentOutOfRangeException()
	{
		Assert.Throws<ArgumentOutOfRangeException>(() => TextCryptography.GenerateSalt(-1));
	}

	[Fact]
	public void GenerateSalt_ProducesDifferentSaltsEachCall()
	{
		var salt1 = TextCryptography.GenerateSalt();
		var salt2 = TextCryptography.GenerateSalt();

		Assert.NotEqual(salt1, salt2);
	}

	[Fact]
	public void EncryptedValue_RecordStruct_Equality()
	{
		var salt = TextCryptography.GenerateSalt();
		EncryptedValue encrypted1 = TextCryptography.Encrypt("value", "key", salt);
		EncryptedValue encrypted2 = TextCryptography.Encrypt("value", "key", salt);

		Assert.Equal(encrypted1, encrypted2);
	}

	[Fact]
	public void EncryptedValue_RecordStruct_Inequality()
	{
		EncryptedValue encrypted1 = TextCryptography.Encrypt("value1");
		EncryptedValue encrypted2 = TextCryptography.Encrypt("value2");

		Assert.NotEqual(encrypted1, encrypted2);
	}

	[Fact]
	public void Encrypt_MultipleCalls_SameInput_SameKeySalt_ProducesSameResult()
	{
		var salt = TextCryptography.GenerateSalt();
		EncryptedValue encrypted1 = TextCryptography.Encrypt("same", "fixedkey", salt);
		EncryptedValue encrypted2 = TextCryptography.Encrypt("same", "fixedkey", salt);

		Assert.Equal(encrypted1, encrypted2);
	}

	[Fact]
	public void Encrypt_DifferentKeys_ProducesDifferentResults()
	{
		var salt = TextCryptography.GenerateSalt();
		EncryptedValue encrypted1 = TextCryptography.Encrypt("data", "key1", salt);
		EncryptedValue encrypted2 = TextCryptography.Encrypt("data", "key2", salt);

		Assert.NotEqual(encrypted1, encrypted2);
	}

	[Fact]
	public void Encrypt_KnownKeyAndSalt_Uses600000Pbkdf2Iterations()
	{
		// Expected value computed independently: PBKDF2-HMAC-SHA256(SHA256(UTF8(key)), salt, 600000, 48 bytes),
		// bytes 0-31 as the AES-256 key, bytes 32-47 as the IV, AES-CBC with PKCS7 over UTF8("hello world").
		// With 100000 iterations the same inputs give "iIV7A2wPwPGbDnfzoEUt2A==".
		const string salt = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";

		EncryptedValue encrypted = TextCryptography.Encrypt("hello world", "fixed-key", salt);

		Assert.Equal("1JNYcux8odlGEeLMp2fFFw==", encrypted.Value);
		Assert.Equal("hello world", TextCryptography.Decrypt(encrypted));
		Assert.True(TextCryptography.AreEqual(encrypted, "hello world"));
		Assert.False(TextCryptography.AreEqual(encrypted, "hello worle"));
	}

	[Theory]
	[InlineData("", "AKtzOZEKFLTcR7W2EOVpPw==")]
	[InlineData("0123456789abcdef", "yymPV3jtgJwzKvBWg4DsB7LCs01igxT0lQZRL3lm6KM=")]
	[InlineData("The quick brown fox jumps over the lazy dog é€", "fZDxEEI8FaRAoEqKrovvGgZw5FL7y+gkMe5kXZJXoOwS6KW9xO/IGxJxEnBOAm/1KaMCqtqHLbZ6yBuOpPLkTw==")]
	public void Encrypt_FixedKeyAndSalt_ProducesTheKnownCipherText(string plainText, string expectedCipherText)
	{
		// 32 bytes 0x00..0x1F, base64-encoded: a fixed salt makes the output deterministic.
		const string salt = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";

		EncryptedValue encrypted = TextCryptography.Encrypt(plainText, "fixed-key", salt);

		Assert.Equal(expectedCipherText, encrypted.Value);
		Assert.Equal(plainText, TextCryptography.Decrypt(encrypted));
	}

	[Fact]
	public void Decrypt_EmptyCipherText_ThrowsCryptographicException()
	{
		// Valid PKCS7-CBC ciphertext is never empty (it is always a positive multiple of the block size), so an
		// empty cipher-text fails the padding check and surfaces as a raw CryptographicException, unlike other
		// malformed inputs which TextCryptography wraps in InvalidOperationException.
		EncryptedValue encrypted = TextCryptography.Encrypt("some value");
		EncryptedValue emptyCipherText = encrypted with { Value = "" };

		Assert.Throws<CryptographicException>(() => TextCryptography.Decrypt(emptyCipherText));
	}
}
