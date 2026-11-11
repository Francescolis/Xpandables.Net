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
/// Sends the correlation context of the caller with every request: <c>X-Correlation-Id</c> and <c>X-Causation-Id</c>,
/// each when the context holds it as printable ASCII (no whitespace or control character) and the request does not
/// carry the header already.
/// </summary>
/// <remarks>Added to every client by <c>AddXRestClient*</c>. The context is read from the registered
/// <see cref="ICorrelationContextAccessor"/>, or from the ambient scope
/// (<see cref="AsyncLocalCorrelationContextAccessor"/>) when none is registered. The trace context (<c>traceparent</c>)
/// is propagated by <see cref="HttpClient"/> itself.</remarks>
internal sealed class RestCorrelationHandler(ICorrelationContextAccessor accessor) : DelegatingHandler
{
	/// <summary>The header of the correlation id.</summary>
	internal const string CorrelationHeader = "X-Correlation-Id";

	/// <summary>The header of the causation id.</summary>
	internal const string CausationHeader = "X-Causation-Id";

	/// <inheritdoc/>
	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);

		CorrelationContext context = accessor.Current;
		Add(request, CorrelationHeader, context.CorrelationId);
		Add(request, CausationHeader, context.CausationId);
		return base.SendAsync(request, cancellationToken);
	}

	private static void Add(HttpRequestMessage request, string name, string? value)
	{
		if (!string.IsNullOrWhiteSpace(value) && !value.AsSpan().ContainsAnyExceptInRange('!', '~') && !request.Headers.NonValidated.Contains(name))
		{
			_ = request.Headers.TryAddWithoutValidation(name, value);
		}
	}
}
