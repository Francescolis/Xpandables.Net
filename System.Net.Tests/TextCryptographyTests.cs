namespace System.Tests;

public sealed class TextCryptographyTests
{
    [Fact]
    public void Encrypt_WithKeyAndSalt_ReturnsEncryptedValue()
    {
        var result = TextCryptography.Encrypt("hello world", "mykey", TextCryptography.GenerateSalt());

        Assert.NotNull(result.Key);
        Assert.NotNull(result.Value);
        Assert.NotNull(result.Salt);
        Assert.NotEqual("hello world", result.Value);
    }

    [Fact]
    public void Encrypt_WithDefaultKeyAndSalt_GeneratesKeyAndSalt()
    {
        var result = TextCryptography.Encrypt("test");

        Assert.NotNull(result.Key);
        Assert.NotNull(result.Salt);
        Assert.NotEmpty(result.Key);
        Assert.NotEmpty(result.Salt);
    }

    [Fact]
    public void Decrypt_Roundtrip_ReturnsOriginalValue()
    {
        const string original = "sensitive data";
        var encrypted = TextCryptography.Encrypt(original);

        var decrypted = TextCryptography.Decrypt(encrypted);

        Assert.Equal(original, decrypted);
    }

    [Fact]
    public void Decrypt_WithSpecificKeyAndSalt_Roundtrip_ReturnsOriginal()
    {
        const string original = "my secret message";
        var salt = TextCryptography.GenerateSalt();

        var encrypted = TextCryptography.Encrypt(original, "mykey", salt);
        var decrypted = TextCryptography.Decrypt(encrypted);

        Assert.Equal(original, decrypted);
    }

    [Fact]
    public void AreEqual_SameValue_ReturnsTrue()
    {
        const string value = "password123";
        var encrypted = TextCryptography.Encrypt(value);

        var result = TextCryptography.AreEqual(encrypted, value);

        Assert.True(result);
    }

    [Fact]
    public void AreEqual_DifferentValue_ReturnsFalse()
    {
        var encrypted = TextCryptography.Encrypt("original");

        var result = TextCryptography.AreEqual(encrypted, "different");

        Assert.False(result);
    }

    [Fact]
    public void AreEqual_NullValue_ThrowsArgumentNullException()
    {
        var encrypted = TextCryptography.Encrypt("test");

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
        var encrypted1 = TextCryptography.Encrypt("value", "key", salt);
        var encrypted2 = TextCryptography.Encrypt("value", "key", salt);

        Assert.Equal(encrypted1, encrypted2);
    }

    [Fact]
    public void EncryptedValue_RecordStruct_Inequality()
    {
        var encrypted1 = TextCryptography.Encrypt("value1");
        var encrypted2 = TextCryptography.Encrypt("value2");

        Assert.NotEqual(encrypted1, encrypted2);
    }

    [Fact]
    public void Encrypt_MultipleCalls_SameInput_SameKeySalt_ProducesSameResult()
    {
        var salt = TextCryptography.GenerateSalt();
        var encrypted1 = TextCryptography.Encrypt("same", "fixedkey", salt);
        var encrypted2 = TextCryptography.Encrypt("same", "fixedkey", salt);

        Assert.Equal(encrypted1, encrypted2);
    }

    [Fact]
    public void Encrypt_DifferentKeys_ProducesDifferentResults()
    {
        var salt = TextCryptography.GenerateSalt();
        var encrypted1 = TextCryptography.Encrypt("data", "key1", salt);
        var encrypted2 = TextCryptography.Encrypt("data", "key2", salt);

        Assert.NotEqual(encrypted1, encrypted2);
    }
}
