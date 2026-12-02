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
using System.Diagnostics.CodeAnalysis;
using System.Results;

namespace System.Rests.ResponseBuilders;

/// <summary>
/// Composes the response of a success without a body: a 204, or a body of length zero. It has no value, whatever the
/// kind of request (a stream request included: there is nothing to enumerate), except an empty JSON Lines page to a paged
/// stream request, which <see cref="RestResponseStreamPagedComposer"/> composes as an empty sequence with the pagination
/// of its headers.
/// </summary>
public sealed class RestResponseNoContentComposer : IRestResponseComposer
{
	/// <inheritdoc/>
	public bool CanCompose(RestResponseContext context)
	{
		ArgumentNullException.ThrowIfNull(context);
		return context.Message.IsSuccessStatusCode && context.HasNoContent && !RestResponses.IsEmptyJsonLinesPage(context);
	}

	/// <inheritdoc/>
	[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
		Justification = "The response is returned to the caller, which owns and disposes it.")]
	public ValueTask<RestResponse> ComposeAsync(
		RestResponseContext context, CancellationToken cancellationToken = default)
	{
		RestResponses.EnsureCanCompose(this, context);
		return new(RestResponses.Create(context, Result.Success(context.Message.StatusCode)));
	}
}
