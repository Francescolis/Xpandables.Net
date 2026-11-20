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

/// <summary>The <see cref="HttpRequestMessage.Options"/> the client sets on a message for the handlers of its
/// pipeline.</summary>
internal static class RestMessageOptions
{
	/// <summary>The stream body the composer built around a stream that can seek: that content, and only that one, can
	/// be serialized again.</summary>
	internal static readonly HttpRequestOptionsKey<HttpContent> SeekableBody = new("Xpandables.Rests.SeekableBody");

	/// <summary>The body before its compression (<see cref="RestAttribute.ContentEncoding"/>): what a retry decides on and
	/// what the request body log shows.</summary>
	internal static readonly HttpRequestOptionsKey<HttpContent> UncompressedBody = new("Xpandables.Rests.UncompressedBody");

	/// <summary>When the client's <see cref="RestClientOptions.Timeout"/> elapses; set when a retry policy may run, so
	/// that it does not wait past it.</summary>
	internal static readonly HttpRequestOptionsKey<DateTimeOffset> Deadline = new("Xpandables.Rests.Deadline");

	/// <summary>The scheme (<see cref="RestAttribute.Scheme"/>) of a secured request that carries no
	/// <c>Authorization</c> header of its own: the client's token provider, when it has one, writes the
	/// header.</summary>
	internal static readonly HttpRequestOptionsKey<string> SecuredScheme = new("Xpandables.Rests.SecuredScheme");

	/// <summary>The token <see cref="RestAuthorizationHandler"/> wrote on the message.</summary>
	internal static readonly HttpRequestOptionsKey<RestToken> Token = new("Xpandables.Rests.Token");
}
