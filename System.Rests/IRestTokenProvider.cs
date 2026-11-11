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
using System.Globalization;

namespace System.Rests;

/// <summary>
/// Supplies the token of the secured requests of one REST client (<see cref="RestAttribute.IsSecured"/>).
/// </summary>
/// <remarks>Registered for one client with <c>AddXRestTokenProvider&lt;TProvider&gt;()</c> on its
/// <see cref="Microsoft.Extensions.DependencyInjection.IHttpClientBuilder"/>, as a singleton: it is called from the
/// client's message handler, outside the caller's scope. The client keeps the token until 30 seconds before
/// <see cref="RestToken.ExpiresOn"/>, asks for one token at a time, and asks again, with
/// <see cref="RestTokenContext.ForceRefresh"/>, when the server answers <c>401</c> to a secured request. A token that
/// expires within 30 seconds, or has already expired, is not kept: a provider that returns one is asked on every
/// request.</remarks>
public interface IRestTokenProvider
{
	/// <summary>Gets a token for the client named in <paramref name="context"/>.</summary>
	/// <param name="context">The client, the scheme the request asks for, and whether the token held was
	/// rejected.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The token.</returns>
	ValueTask<RestToken> GetTokenAsync(RestTokenContext context, CancellationToken cancellationToken);
}

/// <summary>A token sent as the <c>Authorization</c> header of a secured request: <c>{Scheme} {Value}</c>.</summary>
/// <param name="Scheme">The authorization scheme, <c>Bearer</c> for example.</param>
/// <param name="Value">The credentials.</param>
/// <param name="ExpiresOn">When the token expires; <see langword="null"/> when it does not, and it is then kept until
/// the server rejects it.</param>
public sealed record RestToken(string Scheme, string Value, DateTimeOffset? ExpiresOn)
{
	/// <summary>Describes the token by its scheme and expiry, never by its value, which is a credential.</summary>
	/// <returns>The scheme and the expiry.</returns>
	public override string ToString() =>
		$"{Scheme} token, expires {(ExpiresOn is { } expiresOn ? expiresOn.ToString("O", CultureInfo.InvariantCulture) : "never")}";
}

/// <summary>What a token is asked for.</summary>
public sealed class RestTokenContext
{
	/// <summary>Gets the name of the client (the name of its
	/// <see cref="Microsoft.Extensions.DependencyInjection.IHttpClientBuilder"/>).</summary>
	public required string ClientName { get; init; }

	/// <summary>Gets the scheme of the request's attribute (<see cref="RestAttribute.Scheme"/>).</summary>
	public required string Scheme { get; init; }

	/// <summary>Gets whether the server rejected the token the client holds (<c>401</c>): a provider that caches tokens
	/// itself fetches a new one.</summary>
	public bool ForceRefresh { get; init; }
}
