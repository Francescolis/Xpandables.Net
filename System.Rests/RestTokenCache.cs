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
namespace System.Rests;

/// <summary>The token of one client: kept until 30 seconds before it expires, fetched once at a time.</summary>
/// <remarks>A singleton keyed by the client's name: the client's message handlers are rebuilt by
/// <see cref="IHttpClientFactory"/>, the token outlives them.</remarks>
// ponytail: one token per client, whatever the scheme of the request; a cache per scheme if a client ever mixes
// schemes.
internal sealed class RestTokenCache(string clientName, IRestTokenProvider provider, TimeProvider timeProvider) : IDisposable
{
	// A token about to expire is renewed before it is sent: it could expire on its way.
	private static readonly TimeSpan RenewBefore = TimeSpan.FromSeconds(30);

	private readonly SemaphoreSlim _gate = new(1, 1);
	private RestToken? _token;

	// Set by Reject: the next fetch asks the provider for a new token (ForceRefresh), not one it may have cached.
	private volatile bool _rejected;

	/// <summary>Drops <paramref name="token"/>, which the server refused (<c>401</c>) on a request that is not sent
	/// again: the next request asks the provider for a new token. A token that already replaced it is kept.</summary>
	internal void Reject(RestToken token)
	{
		if (ReferenceEquals(Interlocked.CompareExchange(ref _token, null, token), token))
		{
			_rejected = true;
		}
	}

	/// <summary>The token to send. <paramref name="rejected"/> is the token the server just refused (<c>401</c>): it is
	/// replaced, unless another request replaced it already.</summary>
	internal async ValueTask<RestToken> GetAsync(string scheme, RestToken? rejected, CancellationToken cancellationToken)
	{
		if (Usable(Volatile.Read(ref _token), rejected) is { } token)
		{
			return token;
		}

		await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			if (Usable(_token, rejected) is { } current)
			{
				return current;
			}

			RestToken fetched = await provider
				.GetTokenAsync(
					new RestTokenContext
					{
						ClientName = clientName,
						Scheme = scheme,
						ForceRefresh = rejected is not null || _rejected
					},
					cancellationToken)
				.ConfigureAwait(false);
			Volatile.Write(ref _token, fetched);
			_rejected = false;
			return fetched;
		}
		finally
		{
			_ = _gate.Release();
		}
	}

	/// <inheritdoc/>
	public void Dispose() => _gate.Dispose();

	private RestToken? Usable(RestToken? token, RestToken? rejected) =>
		token is not null
		&& !ReferenceEquals(token, rejected)
		&& (token.ExpiresOn is not { } expiresOn || timeProvider.GetUtcNow() < expiresOn - RenewBefore)
			? token
			: null;
}
