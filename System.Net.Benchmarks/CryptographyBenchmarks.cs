using System.Security.Cryptography;
using System.Text;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;

namespace System.Net.Benchmarks;

/// <summary>
/// <see cref="TextCryptography"/> against the same work written with .NET's primitives: AES-256-GCM with a key derived by
/// PBKDF2-HMAC-SHA256 at the library's 600,000 iterations, per call, as the library does. Each call takes a fraction of a
/// second: measured over a few iterations.
/// </summary>
[MemoryDiagnoser]
[SimpleJob(RunStrategy.Monitoring, launchCount: 1, warmupCount: 1, iterationCount: 5)]
public class CryptographyBenchmarks
{
	private const string Key = "a passphrase of the application";
	private const string Text = "jane@example.com";
	private const int Iterations = 600_000;

	private EncryptedValue _encrypted;

	[GlobalSetup]
	public void Setup()
	{
		_encrypted = TextCryptography.Encrypt(Text, Key);
		if (TextCryptography.Decrypt(_encrypted, Key) != Text)
		{
			throw new InvalidOperationException("The round trip failed.");
		}
	}

	[Benchmark(Baseline = true)]
	public byte[] NativeEncrypt()
	{
		byte[] salt = RandomNumberGenerator.GetBytes(16);
		byte[] key = Rfc2898DeriveBytes.Pbkdf2(Key, salt, Iterations, HashAlgorithmName.SHA256, 32);
		byte[] plain = Encoding.UTF8.GetBytes(Text);
		byte[] nonce = RandomNumberGenerator.GetBytes(AesGcm.NonceByteSizes.MaxSize);
		byte[] cipher = new byte[plain.Length];
		byte[] tag = new byte[AesGcm.TagByteSizes.MaxSize];
		using var aes = new AesGcm(key, tag.Length);
		aes.Encrypt(nonce, plain, cipher, tag);
		return cipher;
	}

	[Benchmark]
	public EncryptedValue LibraryEncrypt() => TextCryptography.Encrypt(Text, Key);

	[Benchmark]
	public string LibraryDecrypt() => TextCryptography.Decrypt(_encrypted, Key);
}
