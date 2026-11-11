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
using System.Net;
using System.Net.Http.Headers;

namespace System.Rests;

/// <summary>
/// Sends the token of the client's <see cref="IRestTokenProvider"/> as the <c>Authorization</c> header of every secured
/// request (<see cref="RestAttribute.IsSecured"/>) that carries no credentials of its own, and renews it once when the
/// server answers <c>401</c>.
/// </summary>
/// <remarks>Added by <c>AddXRestTokenProvider&lt;TProvider&gt;()</c>, inside the resilience handler when that one was
/// added first: each attempt is sent with the token current at that time. A request that is not flagged, or whose
/// message carries an <c>Authorization</c> header this handler did not write (an interceptor's, the client's default
/// header), passes through untouched. A <c>401</c> drops the token it answered. The request is then sent again with a
/// new token only when its body can be sent again (<see cref="RestReplay"/>); a body that cannot gets the <c>401</c>,
/// and the next request asks for a new token.</remarks>
internal sealed class RestAuthorizationHandler(RestTokenCache tokens) : DelegatingHandler
{
	/// <inheritdoc/>
	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);

		if (!request.Options.TryGetValue(RestMessageOptions.SecuredScheme, out string? scheme)
			|| (request.Headers.Authorization is not null && !request.Options.TryGetValue(RestMessageOptions.Token, out _)))
		{
			return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
		}

		RestToken token = await tokens.GetAsync(scheme, rejected: null, cancellationToken).ConfigureAwait(false);
		Apply(request, token);
		HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
		if (response.StatusCode != HttpStatusCode.Unauthorized)
		{
			return response;
		}

		if (!RestReplay.IsReplayable(request))
		{
			// The body cannot be sent again: the 401 is the answer, and the next request does not reuse the token.
			tokens.Reject(token);
			return response;
		}

		// The server rejected the token: one new token, one more send. A second 401 is the answer.
		response.Dispose();
		token = await tokens.GetAsync(scheme, rejected: token, cancellationToken).ConfigureAwait(false);
		Apply(request, token);
		return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
	}

	// The token written is kept on the message: a later attempt of the retry policy replaces it with the current one.
	private static void Apply(HttpRequestMessage request, RestToken token)
	{
		request.Headers.Authorization = new AuthenticationHeaderValue(token.Scheme, token.Value);
		request.Options.Set(RestMessageOptions.Token, token);
	}
}
