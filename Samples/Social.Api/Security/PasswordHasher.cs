using Microsoft.Extensions.Options;

namespace Social.Api.Security;

/// <summary>Hashes and verifies passwords with the configured iteration count, as many at a time as there are cores:
/// each call costs the whole PBKDF2 run, and the other requests keep their threads.</summary>
public sealed class PasswordHasher(IOptions<SecurityOptions> options) : IDisposable
{
	private readonly SemaphoreSlim _gate = new(Environment.ProcessorCount);
	private readonly int _iterations = options.Value.PasswordIterations;

	public async ValueTask<string> HashAsync(string password, CancellationToken cancellationToken)
	{
		await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			return System.TextCryptography.HashPassword(password, _iterations);
		}
		finally
		{
			_ = _gate.Release();
		}
	}

	public async ValueTask<bool> VerifyAsync(string password, string hash, CancellationToken cancellationToken)
	{
		await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			return System.TextCryptography.VerifyPassword(password, hash);
		}
		finally
		{
			_ = _gate.Release();
		}
	}

	public void Dispose() => _gate.Dispose();
}
