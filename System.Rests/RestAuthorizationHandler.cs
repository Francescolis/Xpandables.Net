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

/// <summary>
/// An <see cref="HttpClientHandler"/> that completes the credentials of secured requests before they are sent.
/// </summary>
/// <remarks>
/// Register it as the primary handler of the client, with
/// <see langword="ConfigurePrimaryHttpMessageHandler{THandler}(IHttpClientBuilder)"/>.
/// <see cref="ApplySecurityAsync(HttpRequestMessage, CancellationToken)"/> is called for every secured request
/// (<see cref="RestAttribute.IsSecured"/>) that carries no credentials yet: its <c>Authorization</c> header holds only
/// the attribute's <see cref="RestAttribute.Scheme"/>, for the handler to complete. A request whose credentials are
/// already set (by <see cref="IRestBasicAuthentication"/>, <c>RequiresAuthentication</c> or an interceptor) is not
/// passed to it. It is called again for each attempt a retry policy makes, with the message as the previous attempt
/// left it.
/// </remarks>
public abstract class RestAuthorizationHandler : HttpClientHandler
{
	/// <summary>The option that flags a request for <see cref="ApplySecurityAsync(HttpRequestMessage, CancellationToken)"/>.</summary>
	internal static readonly HttpRequestOptionsKey<bool> IsSecuredKey = new(nameof(RestAttribute.IsSecured));

	/// <summary>Calls <see cref="ApplySecurityAsync(HttpRequestMessage, CancellationToken)"/> for a flagged request, then
	/// sends it.</summary>
	/// <param name="request">The HTTP request message.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The response.</returns>
	/// <exception cref="ArgumentNullException">The <paramref name="request"/> is null.</exception>
	protected sealed override async Task<HttpResponseMessage> SendAsync(
		HttpRequestMessage request,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);

		if (request.Options.TryGetValue(IsSecuredKey, out bool isSecured) && isSecured)
		{
			await ApplySecurityAsync(request, cancellationToken)
				.ConfigureAwait(false);
		}

		return await base
			.SendAsync(request, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <summary>
	/// When overridden in a derived class, applies the security on the request message, for example by completing its
	/// <c>Authorization</c> header.
	/// </summary>
	/// <remarks>Called only for a secured request without credentials.</remarks>
	/// <param name="request">The request message to apply security.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	protected abstract Task ApplySecurityAsync(
		HttpRequestMessage request,
		CancellationToken cancellationToken);
}
