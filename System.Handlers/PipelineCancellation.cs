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

namespace System.Handlers;

/// <summary>
/// Cancellation rules shared by the pipeline behaviors.
/// </summary>
internal static class PipelineCancellation
{
	/// <summary>
	/// Determines whether <paramref name="exception"/> is the caller's own cancellation: an
	/// <see cref="OperationCanceledException"/> while <paramref name="cancellationToken"/> is cancelled.
	/// </summary>
	/// <remarks>
	/// Such an exception is the caller's decision, not a failure of the request, and is never handed to an
	/// exception handler — one that turned it into a normal response would hide from the caller that the
	/// request stopped. A cancellation the caller did not request (a timeout inside the handler, for
	/// instance) remains a failure.
	/// </remarks>
	internal static bool IsRequestedBy(Exception exception, CancellationToken cancellationToken) =>
		exception is OperationCanceledException && cancellationToken.IsCancellationRequested;

	/// <summary>
	/// Combines the token the request was dispatched with and the token its sequence is enumerated with.
	/// </summary>
	/// <remarks>
	/// A stream is consumed after the dispatch returns, often with a token of its own
	/// (<c>WithCancellation</c>); the work behind it must observe both. No source is allocated when one of
	/// the tokens cannot be cancelled.
	/// </remarks>
	/// <returns>The linked source to dispose once the enumeration ends, or <see langword="null"/>.</returns>
	internal static CancellationTokenSource? Link(
		CancellationToken dispatchToken,
		CancellationToken enumerationToken,
		out CancellationToken combined)
	{
		if (!enumerationToken.CanBeCanceled || enumerationToken == dispatchToken)
		{
			combined = dispatchToken;
			return null;
		}

		if (!dispatchToken.CanBeCanceled)
		{
			combined = enumerationToken;
			return null;
		}

		CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(dispatchToken, enumerationToken);
		combined = linked.Token;
		return linked;
	}
}
